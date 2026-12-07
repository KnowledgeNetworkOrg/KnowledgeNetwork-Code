using System.Globalization;
using System.Text;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;

/// <summary>
/// The words a run's pull request carries: the title a person recognises, and the body that is
/// the account of the run so far.
/// </summary>
/// <remarks>
/// Built more than once. A run's draft opens once a step after Prepare has pushed, and the
/// coordinator rebuilds its description at every change of the run's state (#144). Landing writes
/// the body when it opens the pull request or one last time before marking a draft ready. Both go
/// through here, so the account a person reads mid-run and the one they read at the end cannot
/// disagree.
/// </remarks>
public sealed class PullRequestWords(
    IStepCommits commits,
    ILogger<PullRequestWords> logger,
    IJudgeSessionList? judgeSessions = null,
    ILockedFilesGuard? lockedFiles = null)
{
    /// <summary>
    /// How much of each of the last round's review replies, and of a Check continued without
    /// resolution, the pull request carries. GitHub refuses a body over 65,536 characters, and these
    /// quotes (up to three once a round has two reviewers) are the sections whose length the tool
    /// does not control; each is cut here, but nothing bounds their sum.
    /// </summary>
    private const int MaxReviewLength = 20_000;

    /// <summary>The most characters GitHub takes in a pull request's description.</summary>
    private const int MaxBodyLength = 65_536;

    /// <summary>The run block's share of a description that is over: a quarter, as #314 proposes.</summary>
    private const int MaxBlockLength = MaxBodyLength / 4;

    private const string ReviewGaveNoVerdict = "The review step did not give a verdict.";

    private const string ReviewDidNotRun = "The review step did not run.";

    private const string ReviewNotReadable =
        "The review step gave a verdict, but its words could not be read back from its commit.";

    private const string EditAfterReview =
        "An edit step ran after this review; its commit says which findings it fixed.";

    private const string NoVerdictRecorded = "No verdict was recorded.";

    private const string StepAccountCut =
        "*The step-by-step account is cut: GitHub takes 65,536 characters.*";

    private const string AnswerNotReadSentence =
        "The conflict judge could not read this answer, so every question in it was counted as answered.";

    /// <summary>
    /// The heading the pull request lists a review's still-open Must fix findings under when a
    /// person answered a decision with Continue without resolution (#165).
    /// </summary>
    internal const string ContinueWithoutResolutionFindingsHeading = "Continued with open findings";

    /// <summary>
    /// The heading the pull request quotes a failing Check under when a person answered a check
    /// decision with Continue without resolution: the change lands although its last Check did not
    /// pass (#195).
    /// </summary>
    internal const string ContinueWithoutResolutionCheckHeading = "Continued without a passing check";

    /// <summary>
    /// The heading the pull request says a run landed with, when a person at a Land-loop decision
    /// chose Continue without resolution (#167).
    /// </summary>
    private const string ContinueWithoutResolutionConflictHeading = "Landed with a conflict";

    /// <summary>
    /// The sentence the continue-without-resolution check section opens with, before the failing
    /// Check's own words.
    /// </summary>
    private const string ContinueWithoutResolutionCheckLead =
        "A person chose to land this change although its last check did not pass. This is what that check said:";

    /// <summary>
    /// The opening sentence instead when a Check later in the run passed — a workflow with a second
    /// Check after the one continued without resolution — so the section does not claim the last
    /// check failed.
    /// </summary>
    private const string ContinueWithoutResolutionCheckLeadLaterPassed =
        "A person chose to carry on although a check did not pass; a later check in this run passed. This is what the failing check said:";

    /// <summary>
    /// The opening sentence instead when a Review sits before the decision: a judge's pause held
    /// back the review block's Check after its sign-off, and the person carried on without it.
    /// </summary>
    private const string ContinueWithoutResolutionCheckLeadNotRun =
        "A person chose to land this change without running its check again after the reviews' fixes.";

    private const string ContinueWithoutResolutionCheckUnreadable =
        "(The check's words could not be read back from its commit.)";

    /// <summary>
    /// What the line naming the review Fixes made after a continued check opens with: once the tests
    /// part has ended no Check runs again, so these reached the pull request untested.
    /// </summary>
    private const string NoCheckRanAfterTheseFixes = "No check ran after these fixes: ";

    /// <summary>
    /// The heading the pull request lists the changes no review saw under: a Fix or Resolve the run
    /// made after its last review, or the stray files a Review or a Check left behind (ADR-013 §10).
    /// </summary>
    private const string ChangedAfterTheLastReviewHeading = "Changed after the last review";

    /// <summary>
    /// The sentence that section opens with, naming the kinds of change it lists, so a reader knows
    /// why a part of the branch has no review after it.
    /// </summary>
    private const string ChangedAfterTheLastReviewLead =
        "No review saw these changes. They were made after the last review: to make the build and tests "
        + "pass, to resolve a conflict with the base branch, by a step that was told only to read, or in "
        + "a locked file the person dropped.";

    /// <summary>The heading the draft names each locked file still waiting for the person under.</summary>
    private const string LockedFilesWaitingHeading = "Locked files waiting for the person";

    /// <summary>The heading every question the judge asked the person is listed under.</summary>
    private const string ConflictJudgeQuestionsHeading = "Raised by the conflict judge";

    /// <summary>The heading every pause, and what was answered at it, is listed under.</summary>
    private const string AskedThePersonHeading = "Where the run asked the person";

    /// <summary>
    /// The reviewer section's heading when the last round had one reviewer. A constant so the order
    /// and the section itself cannot drift apart; its name keeps it out of the heading reflection
    /// test, which would demand both variants of a heading chosen at runtime.
    /// </summary>
    private const string ReviewerFoundTitle = "What the reviewer found";

    /// <summary>The reviewer section's heading when the last round had two reviewers.</summary>
    private const string ReviewersFoundTitle = "What the reviewers found";

    /// <summary>
    /// Every optional section's heading in the order the body writes them. A section is added by
    /// adding its heading here and its line in <see cref="BodyAsync"/>.
    /// </summary>
    private static readonly string[] SectionOrder =
    [
        ReviewerFoundTitle,
        ReviewersFoundTitle,
        StepReply.ScopeNoticeHeading,
        ContinueWithoutResolutionFindingsHeading,
        ContinueWithoutResolutionCheckHeading,
        ContinueWithoutResolutionConflictHeading,
        ConflictJudgeQuestionsHeading,
        AskedThePersonHeading,
        ChangedAfterTheLastReviewHeading,
        LockedFilesWaitingHeading,
    ];

    /// <summary>The card's own title, because that is the sentence a person already recognises.</summary>
    public static string Title(Run run) =>
        run.CardTitle is { Length: > 0 } title ? title : $"Run {run.Id} on {run.Repository}";

    /// <summary>
    /// The body as it stands right now: what the run did, what the reviewer found, what it had to
    /// guess, and how to read it back.
    /// </summary>
    /// <remarks>
    /// Written for a programmer looking at a picture beside the diff. Every fact in it comes from
    /// the run itself or from git. Reading the steps' files can fail — the working copy is gone,
    /// or git cannot be started — and that is said and carried on from rather than thrown: the
    /// body is written after the work is already on GitHub, so a body missing its assumptions list
    /// or its review section is far better than failing a run that is already public.
    /// </remarks>
    public async Task<string> BodyAsync(
        Run run,
        DiffSize size,
        CancellationToken cancellationToken = default,
        string? card = null)
    {
        IReadOnlyList<string> assumptions;
        IReadOnlyList<(string Reply, ReviewVerdict? Verdict)> reviews = [];
        var sections = new Dictionary<string, string>(StringComparer.Ordinal);

        try
        {
            var files = await FilesOfAsync(run, run.Directory!, cancellationToken);

            assumptions = StepReply.AssumptionsIn(files);
            var scopeNotices = StepReply.ScopeNoticesIn(files);

            var last = LastReview(run);
            var partner = CountedPartner(run);
            var reply = await ReviewReplyAsync(run, last?.Step, run.Directory!, cancellationToken);
            var partnerReply = await ReviewReplyAsync(
                run, partner?.Step, run.Directory!, cancellationToken);

            // The block's own last round, which a Land review may have followed and so not be the
            // run's last review. When no Land review follows, the two rounds are the same steps and
            // their words are already read above.
            var blockLast = LastReview(run, blockOnly: true);
            var blockPartner = CountedPartner(run, blockOnly: true);
            var blockReply = blockLast?.Position == last?.Position
                ? reply
                : await ReviewReplyAsync(run, blockLast?.Step, run.Directory!, cancellationToken);
            var blockPartnerReply = blockPartner?.Position == partner?.Position
                ? partnerReply
                : await ReviewReplyAsync(run, blockPartner?.Step, run.Directory!, cancellationToken);

            reviews = RoundWithReplies(run, reply, partnerReply)
                .Select(review => (review.Reply, review.Step.ReviewVerdict))
                .ToList();

            // Only a run with a review step has anything to show here; without one the body is
            // exactly what it was before this section existed.
            Add(
                sections,
                CountedPartner(run) is null ? ReviewerFoundTitle : ReviewersFoundTitle,
                ReviewerSection(run, reply, partnerReply));

            // The notices a step wrote outside the card, carried whole under the step's own heading
            // rather than summarised (#165).
            Add(
                sections,
                StepReply.ScopeNoticeHeading,
                scopeNotices.Count == 0
                    ? null
                    : string.Join(Environment.NewLine, scopeNotices.Select(notice => $"- {notice}")));

            // A loop ended without resolution leaves the reviewer's Must fix findings open, so they
            // stay here with the reviewer's own words.
            Add(
                sections,
                ContinueWithoutResolutionFindingsHeading,
                ContinueWithoutResolutionFindingsSection(run, reply, partnerReply, blockReply, blockPartnerReply));

            // The change lands although its last Check did not pass (#195), so the Check's words
            // travel with it.
            Add(
                sections,
                ContinueWithoutResolutionCheckHeading,
                ContinueWithoutResolutionCheckSection(
                    run, await LastContinueWithoutResolutionCheckReplyAsync(run, run.Directory!, cancellationToken)));

            // These changes came after the last review (ADR-013 §10), so the description says so
            // rather than leaving part of the branch unexplained.
            Add(
                sections,
                ChangedAfterTheLastReviewHeading,
                await ChangedAfterTheLastReviewSectionAsync(run, run.Directory!, cancellationToken));

            // The person has not answered these yet; the draft names each file so they can.
            Add(
                sections,
                LockedFilesWaitingHeading,
                await LockedFilesWaitingSectionAsync(run, card, cancellationToken));

            // A judge's questions and what it was told are part of the run's account even when they
            // were never asked on the pull request.
            Add(
                sections,
                ConflictJudgeQuestionsHeading,
                await ConflictJudgeQuestionsSectionAsync(run, run.Directory!, cancellationToken));

            // Every pause and its answer, so a person can see where the run stopped for them.
            Add(
                sections,
                AskedThePersonHeading,
                await AskedThePersonSectionAsync(run, run.Directory!, cancellationToken));
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not gather what its steps said", run.Id);

            assumptions = [];
            sections.Clear();
            reviews = [];
        }

        // The branch was not merged with the base, so the reader is told the conflict is theirs to resolve.
        Add(sections, ContinueWithoutResolutionConflictHeading, ContinueWithoutResolutionConflictSection(run));

        return Body(
            run,
            size,
            run.BaseBranch!,
            assumptions,
            Ordered(sections),
            RunBlock.Write(run, reviews, assumptions, RunBlockState.Of(run)));
    }

    private static void Add(
        IDictionary<string, string> sections,
        string heading,
        string? text)
    {
        if (text is null)
        {
            return;
        }

        sections[heading] = text;
    }

    private static IReadOnlyList<PullRequestSection> Ordered(IReadOnlyDictionary<string, string> sections) =>
        [.. SectionOrder
            .Where(sections.ContainsKey)
            .Select(heading => new PullRequestSection(heading, sections[heading]))];

    /// <summary>
    /// The body: what the run did, what the reviewer found, what it had to guess, and how to read
    /// it back.
    /// </summary>
    private static string Body(
        Run run,
        DiffSize size,
        string baseBranch,
        IReadOnlyList<string> assumptions,
        IReadOnlyList<PullRequestSection> sections,
        string runBlock)
    {
        // Three parts, so a description over what GitHub takes can lose the step bullets whole
        // before it loses a section or the assumptions.
        var lead = new StringBuilder();
        var steps = new StringBuilder();
        var tail = new StringBuilder();

        // The steps this body names: everything but the landing step, and only those that said what
        // they did. Worked out once here, so the opening line and the list below cannot disagree
        // about which agents did the work.
        var listed = run.Steps
            .SkipLast(1)
            .Where(step => step.Detail is { Length: > 0 })
            .ToList();

        lead.AppendLine(Opening(run, listed));
        lead.AppendLine();

        if (run.CardNumber is { } number)
        {
            // The line GitHub itself reads. Merging this closes the issue, and the project's own
            // automation then moves the card to Done — a transition never written from here.
            lead.AppendLine($"Closes #{number}");
            lead.AppendLine();
        }

        lead.AppendLine("## What the run did");
        lead.AppendLine();

        var level = ReviewLevels.Of(run);
        lead.AppendLine($"The review level was **{level.Name}**: {level.Description}");

        if (NitsLeftAtCutoff(run) is { } cutoff)
        {
            lead.AppendLine();
            lead.AppendLine(cutoff);
        }

        var howItWent = HowItWent(run);

        if (howItWent.Count > 0)
        {
            lead.AppendLine();

            foreach (var line in howItWent)
            {
                lead.AppendLine(line);
            }
        }

        lead.AppendLine();

        foreach (var step in listed)
        {
            steps.AppendLine(Line(run, step));
        }

        foreach (var section in sections)
        {
            tail.AppendLine();
            tail.AppendLine($"## {section.Heading}");
            tail.AppendLine();
            tail.AppendLine(section.Text);
        }

        tail.AppendLine();
        tail.AppendLine("## What the agent assumed");
        tail.AppendLine();

        if (assumptions.Count == 0)
        {
            tail.AppendLine("It recorded nothing that it had to guess at.");
        }
        else
        {
            tail.AppendLine(
                "An unattended agent is never allowed to stop and ask a question, so it is told at "
                + "every step to write down whatever the card left it to decide. This is that list, "
                + "read back out of its own commits. It is the part worth reading before the diff.");
            tail.AppendLine();

            foreach (var assumption in assumptions)
            {
                tail.AppendLine($"- {assumption}");
            }
        }

        // GitHub deletes the branch at merge but keeps pull/<n>/head, so that is where it is read from
        // once the pull request exists.
        var head = run.PullRequestNumber is { } pullRequest ? $"pull/{pullRequest}/head" : run.Branch;
        var logged = run.PullRequestNumber is null ? run.Branch : "FETCH_HEAD";

        tail.AppendLine();
        tail.AppendLine("## Reading it back");
        tail.AppendLine();
        tail.AppendLine(
            $"{size.Describe()}, on `{head}`, cut from `{baseBranch}` at `{run.BaseCommit![..7]}`.");
        tail.AppendLine();
        tail.AppendLine(
            "Every commit carries structured trailers — the run, the step, the card, the agent and "
            + "the outcome — so the history is queryable with git alone:");
        tail.AppendLine();
        tail.AppendLine("```");

        if (run.PullRequestNumber is not null)
        {
            tail.AppendLine($"git fetch origin {head}");
        }

        tail.AppendLine(
            $"git log {run.BaseCommit[..7]}..{logged} --first-parent --format='%(trailers:only=true,unfold=true)'");
        tail.AppendLine("```");

        // The run itself, for a computer that has no record of it. An HTML comment, so GitHub shows
        // the readable account above and not this.
        return Fitted(
            lead.ToString(), steps.ToString(), tail.ToString(), Environment.NewLine + runBlock + Environment.NewLine);
    }

    /// <summary>The Nits the run left at the cutoff, listed, or null when it left none.</summary>
    private static string? NitsLeftAtCutoff(Run run)
    {
        var left = FindingsLedger.Of(run)
            .Where(finding => finding.Status == FindingStatus.Left
                && finding.History.LastOrDefault(history => history.Answer is not null)?.Answer?.Because
                    == FindingsLedger.NitCutoffReason)
            .ToList();

        if (left.Count == 0)
        {
            return null;
        }

        var listed = left.Select(finding => finding.File is { Length: > 0 } file
            ? $"{finding.Id} ({file}{(finding.Line is { } line ? $":{line}" : "")})"
            : finding.Id);

        return $"It left {(left.Count == 1 ? "1 Nit" : $"{left.Count} Nits")} past the Nit cutoff: "
            + $"{string.Join(", ", listed)}.";
    }

    /// <summary>Which profile the run used, and what the starter's own profile or the Run choices changed.</summary>
    private static IReadOnlyList<string> HowItWent(Run run)
    {
        if (run.Picks?.Profile is not { } profile)
        {
            return [];
        }

        var lines = new List<string>();

        lines.Add(profile.IsOwn
            ? $"How this run went came from the starter's own profile **{profile.Name}**."
            : profile.Repository is { Length: > 0 } repository && profile.Commit is { Length: > 0 } commit
                ? $"How this run went came from the profile **{profile.Name}** in `{repository}` at `{commit}`."
                : $"How this run went came from the tool's default profile **{profile.Name}**.");

        if (profile.AskedFor is { Length: > 0 } asked
            && !string.Equals(asked, profile.Name, StringComparison.OrdinalIgnoreCase))
        {
            lines.Add($"It asked for the profile **{asked}**, which was not found, and used **{profile.Name}**.");
        }

        var mine = Changed(run.Picks, ValueSource.Override);
        var own = Changed(run.Picks, ValueSource.OwnProfile);
        var chosen = Changed(run.Picks, ValueSource.RunChoices);

        if (mine.Count > 0)
        {
            lines.Add($"Your own setting chose {Listed(mine)}.");
        }

        if (own.Count > 0)
        {
            lines.Add($"The starter's own profile chose {Listed(own)}.");
        }

        if (chosen.Count > 0)
        {
            lines.Add($"Chosen for this run: {Listed(chosen)}.");
        }

        return lines;
    }

    private static IReadOnlyList<string> Changed(RunPicks picks, ValueSource source)
    {
        var values = new List<string>();

        foreach (var (name, from) in new[]
                 {
                     ("the writer", picks.Writer.From),
                     ("the journey reviewer", picks.Reviewer.From),
                     ("the second reviewer", picks.SecondReviewer.From),
                     ("the judge", picks.JudgeFrom),
                     ("the level", picks.LevelFrom),
                     ("the review limit", picks.ReviewRoundsFrom),
                     ("the check limit", picks.CheckFixesFrom),
                     ("the merge-conflict limit", picks.ConflictRoundsFrom),
                 })
        {
            if (from == source)
            {
                values.Add(name);
            }
        }

        return values;
    }

    private static string Listed(IReadOnlyList<string> values) => values.Count switch
    {
        1 => values[0],
        2 => $"{values[0]} and {values[1]}",
        _ => $"{string.Join(", ", values.Take(values.Count - 1))} and {values[^1]}",
    };

    /// <summary>
    /// The account and the run block, cut to what GitHub takes: step sentences are not bounded, and
    /// a description GitHub refuses fails the landing. The account is its <paramref name="head"/>
    /// (the opening and the lead), the step bullets, and its <paramref name="tail"/> (every section,
    /// the assumptions and how to read it back). A block up to <see cref="MaxBlockLength"/> is kept;
    /// a bigger one is left out first. Then the step bullets go whole, and a sentence says so, before
    /// any section or the assumptions; only if it still does not fit is the end of the tail cut.
    /// </summary>
    public static string Fitted(string head, string steps, string tail, string block)
    {
        if (head.Length + steps.Length + tail.Length + block.Length <= MaxBodyLength)
        {
            return head + steps + tail + block;
        }

        if (block.Length > MaxBlockLength)
        {
            block = "";

            if (head.Length + steps.Length + tail.Length <= MaxBodyLength)
            {
                return head + steps + tail;
            }
        }

        if (steps.Length > 0)
        {
            steps = StepAccountCut + Environment.NewLine;

            if (head.Length + steps.Length + tail.Length + block.Length <= MaxBodyLength)
            {
                return head + steps + tail + block;
            }
        }

        var cut = Environment.NewLine + Environment.NewLine
            + string.Create(CultureInfo.InvariantCulture, $"*The rest is cut: GitHub takes {MaxBodyLength:N0} characters.*")
            + Environment.NewLine;
        var at = Math.Max(0, MaxBodyLength - head.Length - steps.Length - block.Length - cut.Length);

        if (at > 0 && char.IsHighSurrogate(tail[at - 1]))
        {
            at--;
        }

        return head + steps + tail[..at] + cut + block;
    }

    /// <summary>
    /// The pull request's opening line, which names who did the work rather than calling it "a
    /// coding agent".
    /// </summary>
    /// <remarks>
    /// It counts only the steps <paramref name="listed"/>, so it never names an agent that appears
    /// on no line below. A run's steps can name different agents, so it names the one agent when
    /// they agree and names them all when they do not.
    /// </remarks>
    private static string Opening(Run run, IReadOnlyList<RunStep> listed)
    {
        var performed = RunAgents.Performed(run, listed);

        var who = performed.Count switch
        {
            // No listed step names an agent. An agent still did the editing, so the line says so
            // rather than crediting the tool with work the rest of the sentence says it never does.
            0 => "An agent did this card",
            1 => $"The agent {performed[0]} did this card",
            _ => $"The agents {RunAgents.Join(performed)} did this card",
        };

        return who
            + " inside an isolated copy of the repository. Every commit on the branch was written "
            + "by the tool rather than by the agent: the agent edits files and nothing else, and is "
            + "denied git, the GitHub CLI and docker while it works. Every step was pushed to GitHub "
            + "as soon as it finished, so the branch was readable there while the run was still "
            + "working.";
    }

    /// <summary>
    /// One "what the run did" line. An agent step names the agent that performed it, always: this
    /// list is where a reader sees who did what — once the step has run, the program's version, the
    /// model and the effort it ran with. A tool step has no agent to name.
    /// </summary>
    private static string Line(Run run, RunStep step) =>
        step.Performer == RunPerformer.Agent
            ? $"- **{Name(step.Name)}** ({Described(run, step)}) — {step.Detail}"
            : $"- **{Name(step.Name)}** — {step.Detail}";

    /// <summary>
    /// The agent a line names, led by the Review's role once the run has had a second reviewer, so
    /// every round's two reviewers are told apart and not only the last's. A second reviewer still
    /// waiting or running has not been had, so it names no role, as the section's heading counts none.
    /// </summary>
    private static string Described(Run run, RunStep step) =>
        step.Kind == RunStepKind.Review
        && run.Steps.Any(one => one.ReviewerRole == ReviewerRole.Second
            && one.State is not (RunStepState.Waiting or RunStepState.Running))
            ? $"{RoleName(step).ToLowerInvariant()}; {RunAgents.Label(run, step)}"
            : RunAgents.Label(run, step);

    /// <summary>
    /// The guesses the agent wrote down, gathered out of each step's own file.
    /// </summary>
    /// <remarks>
    /// This is the project's answer to its worst failure mode. An agent that cannot ask a question
    /// guesses instead, and a guess nobody wrote down is only ever found by reading the diff line
    /// by line. Asking for the list at the end of every step turns a question a person would have
    /// been interrupted by into something they read at review, which is where they already are.
    /// <para>
    /// Read out of each step's commit rather than off disk (ADR-007), because the commit is the
    /// run's record and the copy on disk is a rendering an agent may have mangled. A step without a
    /// file contributes nothing, which is what an old run — whose words live in commit bodies —
    /// amounts to.
    /// </para>
    /// </remarks>
    private async Task<IReadOnlyList<string>> FilesOfAsync(
        Run run,
        string directory,
        CancellationToken cancellationToken)
    {
        var files = new List<string>();

        for (var position = 0; position < run.Steps.Count; position++)
        {
            var step = run.Steps[position];

            if (step.Commit is not { Length: > 0 } commit)
            {
                continue;
            }

            files.Add(StepFiles.WithoutFindings(await commits.FileAsync(
                directory, commit, StepFiles.PathOf(run, step.Id, step), cancellationToken)));
        }

        return files;
    }

    /// <summary>
    /// Whether the description points at the run's review comment instead of quoting the reviews:
    /// the comment is posted and its address is known. A record that is only about to post, one
    /// that failed, and a posted one with no address leave the quote, because a stop or a refusal
    /// loses the comment and there would be nothing to point at.
    /// </summary>
    /// <remarks>
    /// Public so the section and the Land finish ask one definition.
    /// </remarks>
    public static bool PointsAtTheComment(ReviewComment? comment) =>
        comment is { State: ReviewCommentState.Posted, Url: { Length: > 0 } };

    /// <summary>
    /// The last round's reviews as the body's reviewer section shows them. Until the run's review
    /// comment is posted: the verdict each pressed in bold, its Must fix list as written, and its
    /// Optional and Nit lists folded away — or one sentence saying why there is nothing to quote.
    /// Once it is posted (<see cref="PointsAtTheComment"/>): one line for each review naming its
    /// role, signature and verdict, and a sentence pointing at the comment, which holds the findings.
    /// </summary>
    /// <remarks>
    /// <b>Public because the body is built more than once.</b> Landing writes it, and the
    /// coordinator rebuilds it after every step while a draft is open (#144); both go through this
    /// one method, so the section a person reads mid-run and the section they read at the end
    /// cannot disagree.
    /// <para>
    /// The state decides the sentence for a review that is not quotable: a review that failed
    /// never had a verdict to show, and one that has not finished has none yet. A review that
    /// succeeded pressed one by definition — the step only passes when its reviewer pressed — so
    /// words that cannot be read back get their own sentence rather than the failed one's. The
    /// posted form keeps those sentences where the verdict would stand.
    /// </para>
    /// <para>
    /// When the last round had both reviewers, each is shown in turn under its role and signature,
    /// the journey reviewer's first; <paramref name="partnerReply"/> is the other reviewer's reply.
    /// </para>
    /// </remarks>
    /// <returns>
    /// Null when the run has no review step, which is a run whose body is exactly what it was
    /// before this section existed.
    /// </returns>
    public static string? ReviewerSection(Run run, string reply, string partnerReply = "")
    {
        var round = RoundWithReplies(run, reply, partnerReply);

        if (round.Count == 0)
        {
            return null;
        }

        if (PointsAtTheComment(run.ReviewComment) && run.ReviewComment?.Url is { } address)
        {
            return PointerSection(run, round, address);
        }

        if (round.Count == 1)
        {
            return QuoteOf(run, round[0].Position, round[0].Step, round[0].Reply);
        }

        var section = new StringBuilder();

        foreach (var (position, step, text) in round)
        {
            if (section.Length > 0)
            {
                section.AppendLine();
            }

            section.AppendLine($"### {RoleName(step)}, {RunAgents.Signature(step)}");
            section.AppendLine();
            section.AppendLine(QuoteOf(run, position, step, text));
        }

        return section.ToString().TrimEnd();
    }

    /// <summary>One review's part of the section: its quote, or the sentence saying why there is none.</summary>
    private static string QuoteOf(Run run, int position, RunStep step, string reply) =>
        WhyNothingToQuote(step, reply) ?? Quote(reply, step.ReviewVerdict, EditRanAfter(run, position));

    /// <summary>
    /// The sentence saying why a review has nothing to quote, or null when it has words to show.
    /// One choice for the quoted and the posted forms, so they cannot drift.
    /// </summary>
    private static string? WhyNothingToQuote(RunStep step, string reply)
    {
        // The step's own sentence, so the pull request and the board agree on why it failed (#217).
        if (step.State == RunStepState.Failed)
        {
            return step.Detail is { Length: > 0 } detail ? detail : ReviewGaveNoVerdict;
        }

        if (step.State != RunStepState.Succeeded)
        {
            return ReviewDidNotRun;
        }

        // A review that succeeded pressed a verdict by definition — the step only passes when its
        // reviewer pressed — so an empty reply means the words could not be read back, not that the
        // reviewer stayed silent. #149's unsealed commit is the likeliest way to arrive here, and
        // the board already says so on the step; the body must not contradict it.
        return reply.Trim().Length == 0 ? ReviewNotReadable : null;
    }

    /// <summary>
    /// The posted form of the section: a line for each review, then where its findings are. The
    /// findings are not quoted here because the comment has a row for each.
    /// </summary>
    private static string PointerSection(
        Run run, IReadOnlyList<(int Position, RunStep Step, string Reply)> round, string address)
    {
        var section = new StringBuilder();

        foreach (var (position, step, reply) in round)
        {
            // A Land review judges a merge resolution, not the whole change, so a bare verdict
            // would read as the review block's final word.
            var landLoop = step.Origin == RunStepOrigin.LandLoop ? ", the Land loop's review" : "";
            var lead = $"**{RoleName(step)}**, {RunAgents.Signature(step)}{landLoop}: ";

            if (WhyNothingToQuote(step, reply) is { } sentence)
            {
                section.AppendLine(lead + sentence);

                continue;
            }

            section.AppendLine(lead + (step.ReviewVerdict is { } pressed
                ? $"**{pressed.ToString().ToUpperInvariant()}**"
                : NoVerdictRecorded));

            if (EditRanAfter(run, position))
            {
                section.AppendLine(EditAfterReview);
            }
        }

        section.AppendLine();
        section.AppendLine(
            $"Every review this run made is in [the review comment]({address}) on this pull request, "
            + "one row for each finding, with a link to the words. A long comment goes on in the "
            + "comments after it.");

        return section.ToString().TrimEnd();
    }

    private static string RoleName(RunStep step) =>
        step.ReviewerRole == ReviewerRole.Second ? "Second reviewer" : "Reviewer";

    /// <summary>
    /// A review's reply, read out of the commit that sealed it, or empty when it has none.
    /// </summary>
    private async Task<string> ReviewReplyAsync(
        Run run,
        RunStep? review,
        string directory,
        CancellationToken cancellationToken)
    {
        if (review is not { State: RunStepState.Succeeded, Commit: { Length: > 0 } commit })
        {
            return "";
        }

        return StepFiles.WithoutFindings(await commits.FileAsync(
            directory,
            commit,
            StepFiles.PathOf(run, review.Id, review),
            cancellationToken));
    }

    /// <summary>
    /// The open Must fix findings a person left unresolved, as the pull request shows them, or null
    /// when the loop was not ended by continuing without resolution.
    /// </summary>
    /// <remarks>
    /// A review-loop decision a person answered Continue without resolution is read from the pause
    /// facts, and then only the review's own Must fix findings are listed — a clean review has
    /// nothing open to leave unresolved. A check decision's Continue without resolution says the
    /// same but has no review findings to list, so it is left to
    /// <see cref="ContinueWithoutResolutionCheckSection"/>; so does a decision of the review block's
    /// tests, which is a review-loop decision too. A reviewer's question left open is listed at any
    /// pause, by its id (ADR-014, addendum of 2026-10-14).
    /// <para>
    /// The block's findings come from the block's own last round, never from a Land review that
    /// followed it: the two loops are answered at different pauses, and a Land review's findings
    /// belong under its own answer.
    /// </para>
    /// </remarks>
    /// <param name="reply">
    /// The last review's reply, which is the Land loop's when its review ended without resolution.
    /// </param>
    /// <param name="partnerReply">Its partner's reply.</param>
    /// <param name="blockReply">
    /// The review block's last round replies, or null to read <paramref name="reply"/> as the
    /// block's. A run with no Land review passes the same reply, not null, so this is a plain string
    /// on every call <see cref="BodyAsync"/> makes.
    /// </param>
    /// <param name="blockPartnerReply">The block's partner reply.</param>
    public static string? ContinueWithoutResolutionFindingsSection(
        Run run,
        string reply,
        string partnerReply = "",
        string? blockReply = null,
        string blockPartnerReply = "")
    {
        var section = new StringBuilder();

        if (run.Steps.Any(step => step is
            {
                Kind: RunStepKind.Review,
                Origin: RunStepOrigin.LandLoop,
            })
            && LoopRules.PausesOf(run).Any(pause =>
                pause.Loop == RunStepOrigin.LandLoop
                && pause.Answer == DecideAnswer.ContinueWithoutResolution
                && run.Steps[pause.Position].ForTheLandReview == true))
        {
            foreach (var line in new[] { reply, partnerReply }
                .Where(text => text.Length > 0)
                .SelectMany(StepReply.MustFixFindingsOf))
            {
                section.AppendLine(line);
            }
        }

        if (LoopRules.PausesOf(run).Any(pause =>
            pause.Loop == RunStepOrigin.ReviewLoop
            && pause.Answer == DecideAnswer.ContinueWithoutResolution
            && LoopRules.PartEndedBy(run.Steps[pause.Position]) != RunStepBlockPart.Tests))
        {
            // Both reviewers of the last round looked at the same code, so their two lists are the
            // round's open findings.
            var round = RoundWithReplies(
                run, blockReply ?? reply, blockReply is null ? partnerReply : blockPartnerReply, blockOnly: true);
            var mustFix = (round.Count == 2 ? round.Select(review => review.Reply) : [blockReply ?? reply])
                .SelectMany(StepReply.MustFixFindingsOf)
                .ToList();

            foreach (var line in mustFix)
            {
                section.AppendLine(line);
            }

            // A Fix that ran after this review may already have addressed some of what is listed, and
            // leaving that unsaid would read as though every finding still stood.
            if (mustFix.Count > 0 && LastReview(run, blockOnly: true) is { } review
                && EditRanAfter(run, review.Position))
            {
                section.AppendLine();
                section.AppendLine(EditAfterReview);
            }
        }

        var questions = QuestionsLeftOpen(run)
            .Where(concern => concern.Kind == PauseConcernKind.ReviewerQuestion)
            .ToList();

        if (questions.Count > 0)
        {
            if (section.Length > 0)
            {
                section.AppendLine();
            }

            foreach (var concern in questions)
            {
                section.AppendLine($"- **{concern.Id}** {concern.Sentence} — left open");
            }
        }

        if (section.Length == 0)
        {
            return null;
        }

        return section.ToString().TrimEnd();
    }

    /// <summary>
    /// Each question whose last pause was answered Continue without resolution, by id, in the order
    /// first asked: Continue without resolution is not read, so every question not answered by an
    /// earlier reading is left open there (ADR-014, addendum of 2026-10-14).
    /// </summary>
    private static IReadOnlyList<PauseConcern> QuestionsLeftOpen(Run run)
    {
        var last = new Dictionary<string, (DecideAnswer? Answer, PauseConcern Concern)>(StringComparer.Ordinal);

        foreach (var pause in LoopRules.PausesOf(run))
        {
            foreach (var concern in pause.Concerns.Where(concern =>
                concern.Kind is PauseConcernKind.ReviewerQuestion or PauseConcernKind.JudgeQuestion))
            {
                last[concern.Id] = (pause.Answer, concern);
            }
        }

        return [.. last.Values
            .Where(entry => entry.Answer == DecideAnswer.ContinueWithoutResolution)
            .Select(entry => entry.Concern)];
    }

    /// <summary>
    /// The failing Check's own words, as the pull request shows them when a person answered a check
    /// decision with Continue without resolution, or null when no such decision was answered.
    /// </summary>
    /// <remarks>
    /// The change lands without a passing check (#195), so the Check's words go into the
    /// description for whoever reads the pull request. The reply is read out of the Check's commit
    /// by the caller, like a review's; empty words — no commit, or a file that could not be read
    /// back — are said rather than quoted. A workflow may hold a second Check after the one
    /// continued without resolution; when a later Check passed, the opening sentence says so
    /// instead of claiming the last check failed.
    /// </remarks>
    public static string? ContinueWithoutResolutionCheckSection(Run run, string check)
    {
        if (LastContinueWithoutResolutionCheckDecision(run) is not { } decision)
        {
            return null;
        }

        var laterPassed = run.Steps
            .Skip(decision + 1)
            .Any(step => step is { Kind: RunStepKind.Check, State: RunStepState.Succeeded });

        var section = new StringBuilder();

        // A judge's pause held back the block's Check after a sign-off, so no Check failed: nothing
        // is quoted, and the untested Fixes below say why the section is here.
        if (LoopRules.Before(run, decision) is var before and >= 0 && run.Steps[before].Kind == RunStepKind.Review)
        {
            section.AppendLine(ContinueWithoutResolutionCheckLeadNotRun);
        }
        else
        {
            section.AppendLine(
                laterPassed ? ContinueWithoutResolutionCheckLeadLaterPassed : ContinueWithoutResolutionCheckLead);
            section.AppendLine();
            AppendCheckWords(section, check);
        }

        if (UntestedReviewFixes(run, decision) is { Length: > 0 } untested)
        {
            section.AppendLine();
            section.AppendLine(NoCheckRanAfterTheseFixes + untested);
        }

        return section.ToString().TrimEnd();
    }

    private static void AppendCheckWords(StringBuilder section, string check)
    {
        if (check.Trim().Length == 0)
        {
            section.AppendLine(ContinueWithoutResolutionCheckUnreadable);
        }
        else
        {
            // GitHub refuses a body over 65,536 characters and a Check's reply is not length-bounded,
            // so it is cut the same way a review is.
            var text = check.Length <= MaxReviewLength
                ? check
                : check[..MaxReviewLength] + "\n\n(...truncated)";

            foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
            {
                section.AppendLine($"> {line.TrimEnd('\r')}");
            }
        }
    }

    /// <summary>
    /// The review Fixes that succeeded after the block's last Check before a tests-part decision, by
    /// name and round, which no Check tested; empty when the decision is not one of the tests or none
    /// ran.
    /// </summary>
    /// <remarks>
    /// Once the tests have ended no block Check runs again, so the last one before the decision is
    /// the last that ran: a failing Check tested the review Fixes before it. A judge's pause before
    /// the Check after a sign-off leaves that sign-off's Fixes after the last Check, before the
    /// decision.
    /// </remarks>
    private static string UntestedReviewFixes(Run run, int decision) =>
        LoopRules.PartEndedBy(run.Steps[decision]) == RunStepBlockPart.Tests
            ? string.Join(
                ", ",
                run.Steps
                    .Skip(run.Steps.Take(decision).ToList().FindLastIndex(
                        step => step is { Kind: RunStepKind.Check, BlockPart: not null }) + 1)
                    .Where(step => step is
                    {
                        Kind: RunStepKind.Edit,
                        BlockPart: RunStepBlockPart.Reviews,
                        State: RunStepState.Succeeded,
                    })
                    .Select(step => $"{step.Name} (round {step.Round ?? 0})"))
            : "";

    /// <summary>
    /// The sentence the pull request carries when a person at a Land-loop decision continued
    /// without resolution, or null when no such decision was answered.
    /// </summary>
    /// <remarks>
    /// The branch is known to conflict with the base, so the pull request says so rather than
    /// leaving the person to discover it when GitHub refuses the merge (#167).
    /// </remarks>
    public static string? ContinueWithoutResolutionConflictSection(Run run)
    {
        if (!LoopRules.LandContinuedWithoutResolution(run))
        {
            return null;
        }

        var baseBranch = run.BaseBranch;

        return $"A person chose to land without merging {baseBranch} in. This pull request conflicts "
            + $"with {baseBranch}, and the conflict is resolved on GitHub.";
    }

    /// <summary>
    /// Every question the judge asked, once, with what it saw and the last answer it was given, then
    /// one line counting the situations it recorded without asking. Null when it did neither.
    /// </summary>
    private async Task<string?> ConflictJudgeQuestionsSectionAsync(
        Run run,
        string directory,
        CancellationToken cancellationToken)
    {
        var asked = run.Steps
            .SelectMany(step => (step.Concerns ?? [])
                .Where(concern => concern.Kind == PauseConcernKind.JudgeQuestion)
                .Select(concern => (Step: step, Concern: concern)))
            .GroupBy(entry => entry.Concern.Id)
            .Select(asking => asking.Last())
            .ToList();
        var open = QuestionsLeftOpen(run).Select(concern => concern.Id).ToHashSet(StringComparer.Ordinal);

        var recorded = judgeSessions?.Of(run.Id)
            .Where(session => session.Moment is JudgeMoment.AfterRound or JudgeMoment.BeforeLand)
            .SelectMany(session => session.Situations)
            .Count(situation => !situation.Asked && situation.WrittenBy == "judge") ?? 0;

        if (asked.Count == 0 && recorded == 0)
        {
            return null;
        }

        var section = new StringBuilder();

        foreach (var (step, concern) in asked)
        {
            section.AppendLine($"- **{concern.Id}** {concern.Sentence}");

            if (concern.Seen is { Length: > 0 } seen)
            {
                section.AppendLine($"  It saw: {seen}");
            }

            var words = await DecisionWordsAsync(run, step, directory, cancellationToken);
            section.AppendLine(
                $"  Answer: {AnswerWord(step.Decision)}{WordsClause(words)}{(open.Contains(concern.Id) ? " — left open" : "")}");
        }

        if (recorded > 0)
        {
            if (section.Length > 0)
            {
                section.AppendLine();
            }

            section.AppendLine(
                $"The conflict judge also recorded {recorded} "
                + $"{(recorded == 1 ? "situation" : "situations")} in this run that it did not ask about. "
                + "They are in the reports folder on the machine that ran it.");
        }

        return section.ToString().TrimEnd();
    }

    /// <summary>Every pause in order, each concern by id and kind, and the answer given there.</summary>
    private async Task<string?> AskedThePersonSectionAsync(
        Run run,
        string directory,
        CancellationToken cancellationToken)
    {
        var pauses = LoopRules.PausesOf(run);

        if (pauses.Count == 0)
        {
            return null;
        }

        var section = new StringBuilder();

        foreach (var pause in pauses)
        {
            var step = run.Steps[pause.Position];
            var words = await DecisionWordsAsync(run, step, directory, cancellationToken);

            // A concern asked again keeps the id its first pause gave it; that pause is named by the
            // same number the line beside it uses, not by its step's id.
            var earlier = pause.Concerns
                .Select(concern => concern.Id.Split('.')[0])
                .Where(prefix => prefix != step.Id.ToString())
                .Select(prefix => run.Steps.ToList().FindIndex(one => one.Id.ToString() == prefix))
                .Where(position => position >= 0)
                .Distinct()
                .Select(position => $"pause {position + 1}")
                .ToList();
            var askedAgain = earlier.Count > 0
                ? $" Asked again from {string.Join(", ", earlier)}."
                : "";

            section.AppendLine(
                $"- Pause {pause.Position + 1} ({LoopWord(pause.Loop, step.BlockPart)}): "
                    + $"{AnswerWord(pause.Answer)}{WordsClause(words)}{askedAgain}");

            if (AnswerNotRead(run, pause))
            {
                section.AppendLine($"  {AnswerNotReadSentence}");
            }

            foreach (var concern in pause.Concerns)
            {
                if (concern.Kind == PauseConcernKind.LockedFiles)
                {
                    var file = concern.File is { Length: > 0 } path ? $"`{path}`" : concern.Sentence;
                    var word = concern.Answer;
                    var lapsed = concern.EarlierAllowNoLongerApplies
                        ? " The change you allowed no longer applies to the newer base, so the earlier Allow no longer counts."
                        : "";

                    section.AppendLine($"  - {concern.Id} (locked file): {file} — {AnswerWord(word)}.{lapsed}");

                    continue;
                }

                if (concern.Kind == PauseConcernKind.OutsideCard)
                {
                    section.AppendLine(
                        $"  - {concern.Id} ({ConcernWord(concern.Kind)}): {concern.Sentence} — {AnswerWord(concern.Answer)}.");

                    continue;
                }

                var seen = concern.Seen is { Length: > 0 } value ? $" It saw: {value}" : "";

                section.AppendLine($"  - {concern.Id} ({ConcernWord(concern.Kind)}): {concern.Sentence}{seen}");

                if (concern.Missing is { Length: > 0 } missing)
                {
                    section.AppendLine($"    What was missing: {missing.ReplaceLineEndings(" ").Trim()}");
                }
            }
        }

        return section.ToString().TrimEnd();
    }

    /// <summary>
    /// Whether the conflict judge should have read a pause's answer and did not: its session ended
    /// other than done, or ended done having pressed questions that no later pause carries because
    /// the tool stopped before writing them. A reading still due or running, and a run answered
    /// before readings existed, are not "not read".
    /// </summary>
    private bool AnswerNotRead(Run run, PauseFacts pause)
    {
        var step = run.Steps[pause.Position];

        if (judgeSessions is null
            || run.Judge is null
            || pause.Answer != DecideAnswer.ContinueWithFeedback
            || LoopRules.QuestionsOf(step).Count == 0
            || judgeSessions.Of(run.Id).LastOrDefault(session =>
                session.Moment == JudgeMoment.AfterAnswer
                && session.StepId == step.Id
                && session.StepAttempt == step.Attempt) is not { } reading
            || reading.Outcome is null)
        {
            return false;
        }

        if (reading.Outcome != JudgeSessionOutcome.Done)
        {
            return true;
        }

        var pressed = reading.Situations.Where(situation => situation.StillOpen is not null).ToList();

        return pressed.Count > 0
            && !pressed.Any(press => run.Steps
                .Skip(pause.Position + 1)
                .Any(later => (later.Concerns ?? []).Any(concern => concern.Id == press.StillOpen)));
    }

    private static string ConcernWord(PauseConcernKind kind) => kind switch
    {
        PauseConcernKind.LoopReason => "the loop's reason",
        PauseConcernKind.ReviewerQuestion => "a reviewer's question",
        PauseConcernKind.JudgeQuestion => "the judge's question",
        PauseConcernKind.OutsideCard => "a card from outside",
        _ => "locked files",
    };

    /// <summary>
    /// Which loop a pause belongs to, as the account names it. A pause of the review block's tests is
    /// a review-loop decision by origin, but it is about a failing Check, so it is named for its part.
    /// </summary>
    private static string LoopWord(RunStepOrigin loop, RunStepBlockPart? part) => loop switch
    {
        RunStepOrigin.ReviewLoop when part == RunStepBlockPart.Tests => "review block's tests",
        RunStepOrigin.ReviewLoop => "review loop",
        RunStepOrigin.LandLoop => "Land loop",
        RunStepOrigin.ConflictJudge => "conflict judge",
        RunStepOrigin.LockedFiles => "locked files",
        RunStepOrigin.OutsideCard => "outside card",
        _ => "workflow",
    };

    private static string AnswerWord(DecideAnswer? answer) => answer switch
    {
        DecideAnswer.ContinueWithFeedback => "continued with feedback",
        DecideAnswer.ContinueWithoutResolution => "continued anyway",
        DecideAnswer.Allow => "allowed",
        DecideAnswer.Drop => "dropped",
        DecideAnswer.Pause => "paused",
        _ => "not answered yet",
    };

    private static string WordsClause(string? words) =>
        words is { Length: > 0 } ? $" with: {words.ReplaceLineEndings(" ").Trim()}" : "";

    private async Task<string?> DecisionWordsAsync(
        Run run,
        RunStep step,
        string directory,
        CancellationToken cancellationToken)
    {
        if (step.Commit is not { Length: > 0 } commit)
        {
            return null;
        }

        try
        {
            return StepFiles.WithoutFindings(await commits.FileAsync(
                directory, commit, StepFiles.PathOf(run, step.Id, step), cancellationToken));
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not read the answer at {Step}", run.Id, step.Name);

            return null;
        }
    }

    /// <summary>
    /// The changes no review saw, as the body lists them: every step after which no Review step
    /// succeeded that is a Fix or Resolve which changed something of its own, or a Review or Check
    /// whose stray files were committed apart. Null when there are none.
    /// </summary>
    /// <remarks>
    /// A Fix a later review saw is not named: it is exactly the change a review read. A Fix that
    /// changed only the run's own record and words changed nothing of the work, because
    /// <see cref="IStepCommits.MeasureAsync"/> leaves the run records' folder,
    /// <see cref="RunRecordFile.RunsFolder"/>, out.
    /// </remarks>
    private async Task<string?> ChangedAfterTheLastReviewSectionAsync(
        Run run,
        string directory,
        CancellationToken cancellationToken)
    {
        var named = new List<string>();

        for (var position = 0; position < run.Steps.Count; position++)
        {
            var step = run.Steps[position];

            if (!await ChangedAfterTheLastReviewAsync(run, position, step, directory, cancellationToken))
            {
                continue;
            }

            var line = Line(run, step);

            if (step.FilesCommittedApart.Count > 0)
            {
                line += $" It left {FileListText.FilesNamed(step.FilesCommittedApart)}.";
            }

            named.Add(line);
        }

        // A Drop the person gave at a locked-files decision is a change no review saw, listed by the
        // same rule: no Review succeeded after it.
        for (var position = 0; position < run.Steps.Count; position++)
        {
            if (await DroppedLineAsync(run, position, directory, cancellationToken) is { } dropped)
            {
                named.Add(dropped);
            }
        }

        // A judge session that left files is a change no review saw, listed by the same rule as a
        // step's: no Review succeeded after the step it followed. A locked file it touched was put
        // back, which the line names so a reader knows nothing of it stayed.
        foreach (var session in judgeSessions?.Of(run.Id) ?? [])
        {
            if (session.FilesLeft.Count == 0 && session.FilesPutBack.Count == 0)
            {
                continue;
            }

            var position = run.Steps.ToList().FindIndex(step => step.Id == session.StepId);

            if (position < 0
                || run.Steps.Skip(position + 1)
                    .Any(later => later is { Kind: RunStepKind.Review, State: RunStepState.Succeeded }))
            {
                continue;
            }

            var followed = run.Steps[position];
            var after = followed.Round is { } round
                ? $"after {followed.Name} (round {round})"
                : $"after {followed.Name}";
            // A bullet like the step lines above it: a plain line straight after a bullet would run
            // into it on GitHub and read as part of that step's line.
            var line = $"- The conflict judge's session {session.Number}, {after}, ";

            if (session.FilesLeft.Count > 0)
            {
                line += $"changed {FileListText.FilesNamed(session.FilesLeft)}; it was committed apart.";
            }
            else
            {
                line += "changed no file the tool kept.";
            }

            if (session.FilesPutBack.Count > 0)
            {
                line += $" It also changed the locked file {FileListText.FilesNamed(session.FilesPutBack)}, which was put back.";
            }

            named.Add(line);
        }

        if (named.Count == 0)
        {
            return null;
        }

        var section = new StringBuilder();

        section.AppendLine(ChangedAfterTheLastReviewLead);
        section.AppendLine();

        foreach (var line in named)
        {
            section.AppendLine(line);
        }

        return section.ToString().TrimEnd();
    }

    /// <summary>The locked files still unanswered, or null when there are none.</summary>
    private async Task<string?> LockedFilesWaitingSectionAsync(
        Run run,
        string? card,
        CancellationToken cancellationToken)
    {
        if (lockedFiles is null || run.Directory is not { Length: > 0 } directory)
        {
            return null;
        }

        IReadOnlyList<string> waiting;

        try
        {
            waiting = await lockedFiles.UnallowedAsync(
                directory, run, card ?? run.CardTitle, cancellationToken);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not list its locked files for the pull request", run.Id);

            return null;
        }

        if (waiting.Count == 0)
        {
            return null;
        }

        var section = new StringBuilder();

        foreach (var file in waiting)
        {
            section.AppendLine(
                $"- `{file}` — the change is on this branch and will not be published until you allow or drop it.");
        }

        return section.ToString().TrimEnd();
    }

    /// <summary>The line for a pause whose held files were dropped, or null when it dropped none or a review saw it.</summary>
    private async Task<string?> DroppedLineAsync(
        Run run,
        int position,
        string directory,
        CancellationToken cancellationToken)
    {
        var step = run.Steps[position];

        if (step.Concerns is not { } concerns)
        {
            return null;
        }

        var dropped = concerns
            .Where(concern => concern.Kind == PauseConcernKind.LockedFiles
                && concern.Answer == DecideAnswer.Drop
                && concern.File is { Length: > 0 })
            .Select(concern => concern.File!)
            .ToList();

        if (run.Steps
            .Skip(position + 1)
            .Any(later => later is { Kind: RunStepKind.Review, State: RunStepState.Succeeded }))
        {
            return null;
        }

        if (dropped.Count == 0)
        {
            return null;
        }

        // A bullet, like the step lines it sits among: see the conflict judge's line.
        var names = FileListText.FilesNamed([.. dropped.Select(file => $"`{file}`")]);
        var line = $"- The person dropped the change to the locked {(dropped.Count == 1 ? "file" : "files")} {names}.";

        foreach (var file in dropped)
        {
            var ran = await AgentStepsWhileInForceAsync(run, position, directory, file, cancellationToken);

            if (ran.Count > 0)
            {
                line += $" `{file}` was in force, in the agent's version, while these steps ran: {string.Join(", ", ran)}.";
            }
        }

        return line;
    }

    /// <summary>The agent steps that ran between the commit last changing a file and the Drop.</summary>
    private async Task<IReadOnlyList<string>> AgentStepsWhileInForceAsync(
        Run run,
        int decision,
        string directory,
        string file,
        CancellationToken cancellationToken)
    {
        if (lockedFiles is null)
        {
            return [];
        }

        var changedAt = -1;

        for (var position = 0; position < decision; position++)
        {
            if (run.Steps[position].Commit is not { Length: > 0 } commit)
            {
                continue;
            }

            try
            {
                if ((await lockedFiles.HeldByAsync(directory, commit, cancellationToken))
                    .Contains(file, StringComparer.Ordinal))
                {
                    changedAt = position;
                }
            }
            catch (GitCommandException ex)
            {
                logger.LogWarning(ex, "Run {RunId} could not read a step's held files", run.Id);

                return [];
            }
        }

        // A change no step's commit names, such as a person's own, was never an agent's version,
        // so no step ran while it was in force.
        if (changedAt < 0)
        {
            return [];
        }

        return run.Steps
            .Skip(changedAt + 1)
            .Take(decision - changedAt - 1)
            .Where(step => step.Performer == RunPerformer.Agent)
            .Select(step => step.Name.ToLowerInvariant())
            .ToList();
    }

    /// <summary>
    /// Whether one step is a change no review saw: a Fix or Resolve that changed something of the
    /// work, or a Review or Check whose stray files were committed apart.
    /// </summary>
    private async Task<bool> ChangedAfterTheLastReviewAsync(
        Run run,
        int position,
        RunStep step,
        string directory,
        CancellationToken cancellationToken)
    {
        // A review that ran after this step saw its change, so this is not one no review saw.
        if (run.Steps
            .Skip(position + 1)
            .Any(later => later is { Kind: RunStepKind.Review, State: RunStepState.Succeeded }))
        {
            return false;
        }

        if (step.Kind is RunStepKind.Review or RunStepKind.Check)
        {
            return step.FilesCommittedApart.Count > 0;
        }

        // A Fix or a Resolve is an Edit the workflow did not write. It counts only when it succeeded
        // and its commit changed something beyond the run's own record and words, which
        // MeasureAsync leaves out because they are under the run records' folder.
        if (step is not { Kind: RunStepKind.Edit, State: RunStepState.Succeeded }
            || step.Origin == RunStepOrigin.Workflow)
        {
            return false;
        }

        // When what it changed cannot be told — its commit was never recorded, or git cannot
        // measure it — it is named. This section warns the owner, so an unknown errs toward
        // saying so, and one failed measurement must not empty the rest of the body.
        if (step.Commit is not { Length: > 0 } commit || step.StartCommit is not { Length: > 0 } start)
        {
            return true;
        }

        try
        {
            return (await commits.MeasureAsync(directory, start, commit, cancellationToken)).Files > 0;
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not measure its {Step} step", run.Id, step.Name);

            return true;
        }
    }

    /// <summary>
    /// The Check directly before the last check decision a person continued without resolution,
    /// with its position, or null when there is no such decision or no Check before it.
    /// </summary>
    private static (int Position, RunStep Step)? LastContinueWithoutResolutionCheck(Run run) =>
        LastContinueWithoutResolutionCheckDecision(run) is { } decision
        && LoopRules.Before(run, decision) is var before and >= 0
        && run.Steps[before].Kind == RunStepKind.Check
            ? (before, run.Steps[before])
            : null;

    /// <summary>
    /// The position of the last check decision a person continued without resolution, or null when
    /// there is none.
    /// </summary>
    private static int? LastContinueWithoutResolutionCheckDecision(Run run) =>
        LoopRules.PausesOf(run)
            .LastOrDefault(pause =>
                ((pause.Loop == RunStepOrigin.LandLoop && run.Steps[pause.Position].ForACheck == true)
                    || LoopRules.PartEndedBy(run.Steps[pause.Position]) == RunStepBlockPart.Tests)
                && pause.Answer == DecideAnswer.ContinueWithoutResolution)
            ?.Position;

    /// <summary>
    /// The last unresolved Check's reply, read out of the commit that sealed it, or empty when
    /// there is none or its words could not be read back.
    /// </summary>
    private async Task<string> LastContinueWithoutResolutionCheckReplyAsync(
        Run run,
        string directory,
        CancellationToken cancellationToken)
    {
        if (LastContinueWithoutResolutionCheck(run) is not { } check
            || check.Step.Commit is not { Length: > 0 } commit)
        {
            return "";
        }

        return StepFiles.WithoutFindings(await commits.FileAsync(
            directory,
            commit,
            StepFiles.PathOf(run, check.Step.Id, check.Step),
            cancellationToken));
    }

    /// <summary>
    /// The last step of kind Review that has started, or the last one when none has, with its
    /// position; null when the run has none. <paramref name="blockOnly"/> passes the Land loop's
    /// reviews over, for a caller that wants the review block's own last round.
    /// </summary>
    /// <remarks>
    /// A Review the loop has only queued must not hide the findings of the one before it, which is
    /// what a closed draft would otherwise show after the Fix between them failed. A second reviewer
    /// that is still running is passed over too: its words are not in yet, and the draft is rebuilt
    /// while it works.
    /// </remarks>
    private static (int Position, RunStep Step)? LastReview(Run run, bool blockOnly = false)
    {
        (int Position, RunStep Step)? passedOver = null;

        for (var position = run.Steps.Count - 1; position >= 0; position--)
        {
            var review = run.Steps[position];

            if (review.Kind != RunStepKind.Review
                || (blockOnly && review is { Origin: RunStepOrigin.LandLoop }))
            {
                continue;
            }

            if (review.State != RunStepState.Waiting
                && !(review.ReviewerRole == ReviewerRole.Second && review.State == RunStepState.Running))
            {
                return (position, review);
            }

            passedOver ??= (position, review);
        }

        return passedOver;
    }

    /// <summary>
    /// The last review's partner when the last round had both reviewers: the nearest Review of the
    /// other role, once it has ended. A partner still waiting, as the second reviewer is while the
    /// journey reviewer's result is shown, or still running, or after the journey reviewer failed,
    /// does not count.
    /// </summary>
    private static (int Position, RunStep Step)? CountedPartner(Run run, bool blockOnly = false)
    {
        if (LastReview(run, blockOnly) is not { } last
            || LoopRules.PartnerOf(run, last.Position) is not { } at
            || run.Steps[at].State is RunStepState.Waiting or RunStepState.Running)
        {
            return null;
        }

        return (at, run.Steps[at]);
    }

    /// <summary>
    /// The last round's reviews with their replies, the journey reviewer's first: the last review
    /// alone, or with its counted partner. <paramref name="reply"/> is the last review's and
    /// <paramref name="partnerReply"/> its partner's.
    /// </summary>
    private static IReadOnlyList<(int Position, RunStep Step, string Reply)> RoundWithReplies(
        Run run, string reply, string partnerReply, bool blockOnly = false)
    {
        if (LastReview(run, blockOnly) is not { } last)
        {
            return [];
        }

        if (CountedPartner(run, blockOnly) is not { } partner)
        {
            return [(last.Position, last.Step, reply)];
        }

        return last.Step.ReviewerRole == ReviewerRole.Second
            ? [(partner.Position, partner.Step, partnerReply), (last.Position, last.Step, reply)]
            : [(last.Position, last.Step, reply), (partner.Position, partner.Step, partnerReply)];
    }

    /// <summary>
    /// Whether a Fix ran after this review. Its commit is what says which findings it fixed, so the
    /// sentence about it is only true once that step has finished. A Land loop's Resolve is an Edit
    /// too, but it answers a merge rather than a review, so it does not count.
    /// </summary>
    private static bool EditRanAfter(Run run, int position) =>
        run.Steps
            .Skip(position + 1)
            .Any(step => step is { Kind: RunStepKind.Edit, State: RunStepState.Succeeded }
                && !LoopRules.IsResolve(step));

    /// <summary>
    /// A review's reply as the section shows it: the verdict the reviewer pressed in bold, the
    /// reply as written up to the Optional or Nit heading, and the Optional and Nit lists folded
    /// into a details block.
    /// </summary>
    /// <remarks>
    /// The reply is quoted as written rather than re-laid out around a verdict line, because the
    /// verdict no longer lives in it (ADR-010 §1): a line that looks like a verdict is just prose
    /// now, and one the reviewer wrote is kept.
    /// </remarks>
    private static string Quote(string reply, ReviewVerdict? verdict, bool editRanAfter)
    {
        // GitHub refuses a pull request body over 65,536 characters, and a review is the one
        // section whose length the tool does not control. Cut before the layout, so a truncated
        // reply never leaves half a details block behind; an open code fence is closed below.
        var text = reply.Length <= MaxReviewLength
            ? reply
            : reply[..MaxReviewLength] + "\n\n(...truncated)";

        var lines = text
            .Replace("\r\n", "\n")
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .ToList();

        var optionalAt = lines.FindIndex(line => StepReply.SectionOf(line) == StepReply.Section.Optional);
        var nitAt = lines.FindIndex(line => StepReply.SectionOf(line) == StepReply.Section.Nit);
        var foldAt = optionalAt < 0 ? nitAt : nitAt < 0 ? optionalAt : Math.Min(optionalAt, nitAt);
        var hasNits = StepReply.HasNitFindings(text);

        // Everything before the first Optional or Nit heading is the Must fix part, as written —
        // including any prose the reviewer put before the heading, because this section carries
        // the reviewer's words and dropping some of them would be the one thing it must not do.
        // An assumptions line with words after the heading is dropped: the assumptions section
        // already collects those. A bare heading is kept, since AssumptionsIn carries nothing from
        // it, and dropping it would leave its lines reading as findings.
        var mustFix = WithFencesClosed(Block(lines, 0, foldAt >= 0 ? foldAt : lines.Count));
        var optionalAndNits = WithFencesClosed(
            Block(lines, foldAt >= 0 ? foldAt : lines.Count, lines.Count));

        var section = new StringBuilder();

        if (verdict is { } pressed)
        {
            section.AppendLine($"**{pressed.ToString().ToUpperInvariant()}**");
        }

        if (mustFix.Count > 0)
        {
            if (section.Length > 0)
            {
                section.AppendLine();
            }

            foreach (var line in mustFix)
            {
                section.AppendLine(line);
            }
        }

        if (optionalAndNits.Count > 0)
        {
            if (section.Length > 0)
            {
                section.AppendLine();
            }

            var summary = hasNits ? "Optional findings and nits" : "Optional findings";

            section.AppendLine($"<details><summary>{summary}</summary>");
            section.AppendLine();

            foreach (var line in optionalAndNits)
            {
                section.AppendLine(line);
            }

            section.AppendLine("</details>");
        }

        if (editRanAfter)
        {
            section.AppendLine();
            section.AppendLine(EditAfterReview);
        }

        return section.ToString().TrimEnd();
    }

    /// <summary>
    /// One block of the reply: the lines from one heading to the next, less any assumptions line
    /// that carries words and the blank lines around the edges.
    /// </summary>
    private static IReadOnlyList<string> Block(IReadOnlyList<string> lines, int from, int to)
    {
        var kept = new List<string>();

        for (var index = from; index < to; index++)
        {
            if (StepReply.AssumptionsWordsOf(lines[index]) is not { Length: > 0 })
            {
                kept.Add(lines[index]);
            }
        }

        var first = 0;
        var last = kept.Count;

        while (first < last && kept[first].Trim().Length == 0)
        {
            first++;
        }

        while (last > first && kept[last - 1].Trim().Length == 0)
        {
            last--;
        }

        return kept[first..last];
    }

    /// <summary>
    /// The block with a closing fence added when it holds an odd number of them.
    /// </summary>
    /// <remarks>
    /// A review often quotes code, and a cut that lands inside a fence — or a reviewer who simply
    /// left one open — would otherwise turn everything after it, the details block and the rest of
    /// the body, into code. Each block is closed on its own, so a fence left open in the Must fix
    /// part cannot swallow the Optional list either.
    /// </remarks>
    private static IReadOnlyList<string> WithFencesClosed(IReadOnlyList<string> lines)
    {
        var fences = lines.Count(line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));

        return fences % 2 == 1 ? [.. lines, "```"] : lines;
    }

    private static string Name(string step) => step.ToLowerInvariant();
}
