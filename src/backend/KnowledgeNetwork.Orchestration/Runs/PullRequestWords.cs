using System.Globalization;
using System.Text;
using KnowledgeNetwork.Orchestration.Git;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>
/// The words a run's pull request carries: the title a person recognises, and the body that is
/// the account of the run so far.
/// </summary>
/// <remarks>
/// Built more than once. Landing writes the body when it opens the pull request or one last time
/// before marking a draft ready, and the coordinator rebuilds it after every step that writes a
/// commit while the draft is open (#144). Both go through here, so the account a person reads
/// mid-run and the one they read at the end cannot disagree.
/// </remarks>
public sealed class PullRequestWords(IStepCommits commits, ILogger<PullRequestWords> logger)
{
    /// <summary>
    /// How much of the last review's reply, and of a Check continued without resolution, the pull
    /// request carries. GitHub refuses a body over 65,536 characters, and these two quotes are the
    /// sections whose length the tool does not control; each is cut here, but nothing bounds their
    /// sum.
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

    /// <summary>
    /// The heading a Review or a Fix writes a non-blocking scope observation under, and the same
    /// heading the pull request's description repeats it under (#165).
    /// </summary>
    private const string ScopeNoticeHeading = "Noticed outside this card's scope";

    /// <summary>
    /// The heading the pull request lists a review's still-open Must fix findings under when a
    /// person answered a decision with Continue without resolution (#165).
    /// </summary>
    private const string ContinueWithoutResolutionFindingsHeading = "Continued with open findings";

    /// <summary>
    /// The heading the pull request quotes a failing Check under when a person answered a check
    /// decision with Continue without resolution: the change lands although its last Check did not
    /// pass (#195).
    /// </summary>
    private const string ContinueWithoutResolutionCheckHeading = "Continued without a passing check";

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

    private const string ContinueWithoutResolutionCheckUnreadable =
        "(The check's words could not be read back from its commit.)";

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
    public async Task<string> BodyAsync(Run run, DiffSize size, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> assumptions;
        IReadOnlyList<string> scopeNotices;
        string? reviewerSection;
        string? withoutResolutionFindings;
        string? withoutResolutionCheck;
        var reply = "";

        try
        {
            var files = await FilesOfAsync(run, run.Directory!, cancellationToken);

            assumptions = AssumptionsIn(files);
            scopeNotices = ScopeNoticesIn(files);

            reply = await LastReviewReplyAsync(run, run.Directory!, cancellationToken);

            reviewerSection = ReviewerSection(run, reply);
            withoutResolutionFindings = ContinueWithoutResolutionFindingsSection(run, reply);
            withoutResolutionCheck = ContinueWithoutResolutionCheckSection(
                run, await LastContinueWithoutResolutionCheckReplyAsync(run, run.Directory!, cancellationToken));
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not gather what its steps said", run.Id);

            assumptions = [];
            scopeNotices = [];
            reviewerSection = null;
            withoutResolutionFindings = null;
            withoutResolutionCheck = null;
            reply = "";
        }

        return Body(
            run,
            size,
            run.BaseBranch!,
            assumptions,
            scopeNotices,
            reviewerSection,
            withoutResolutionFindings,
            withoutResolutionCheck,
            ContinueWithoutResolutionConflictSection(run),
            RunBlock.Write(run, reply, assumptions));
    }

    /// <summary>
    /// The body: what the run did, what the reviewer found, what it had to guess, and how to read
    /// it back.
    /// </summary>
    private static string Body(
        Run run,
        DiffSize size,
        string baseBranch,
        IReadOnlyList<string> assumptions,
        IReadOnlyList<string> scopeNotices,
        string? reviewerSection,
        string? withoutResolutionFindings,
        string? withoutResolutionCheck,
        string? withoutResolutionConflict,
        string runBlock)
    {
        var body = new StringBuilder();

        // The steps this body names: everything but the landing step, and only those that said what
        // they did. Worked out once here, so the opening line and the list below cannot disagree
        // about which agents did the work.
        var listed = run.Steps
            .SkipLast(1)
            .Where(step => step.Detail is { Length: > 0 })
            .ToList();

        body.AppendLine(Opening(run, listed));
        body.AppendLine();

        if (run.CardNumber is { } number)
        {
            // The line GitHub itself reads. Merging this closes the issue, and the project's own
            // automation then moves the card to Done — a transition never written from here.
            body.AppendLine($"Closes #{number}");
            body.AppendLine();
        }

        body.AppendLine("## What the run did");
        body.AppendLine();

        foreach (var step in listed)
        {
            body.AppendLine(Line(run, step));
        }

        // Written only when the run has a review step at all: a run with none gets the body it got
        // before this section existed, and an empty heading would read as a review that found
        // nothing rather than no review at all.
        if (reviewerSection is not null)
        {
            body.AppendLine();
            body.AppendLine("## What the reviewer found");
            body.AppendLine();
            body.AppendLine(reviewerSection);
        }

        // The reviewer's or fixer's own words about a change this card does not own, carried whole
        // rather than filed anywhere: the tool files nothing (#165).
        if (scopeNotices.Count > 0)
        {
            body.AppendLine();
            body.AppendLine($"## {ScopeNoticeHeading}");
            body.AppendLine();

            foreach (var notice in scopeNotices)
            {
                body.AppendLine($"- {notice}");
            }
        }

        // A loop the person ended with Continue without resolution: the review's open findings are
        // listed where a later reader sees them rather than silently dropped.
        if (withoutResolutionFindings is not null)
        {
            body.AppendLine();
            body.AppendLine($"## {ContinueWithoutResolutionFindingsHeading}");
            body.AppendLine();
            body.AppendLine(withoutResolutionFindings);
        }

        // A check decision the person answered Continue without resolution: the change lands without
        // a passing check, so the failing Check's own words go where the reviewer sees them (#195).
        if (withoutResolutionCheck is not null)
        {
            body.AppendLine();
            body.AppendLine($"## {ContinueWithoutResolutionCheckHeading}");
            body.AppendLine();
            body.AppendLine(withoutResolutionCheck);
        }

        // A Land-loop decision the person answered Continue without resolution: the branch was not
        // merged with the base, so whoever reads the pull request is told the conflict is theirs to
        // resolve.
        if (withoutResolutionConflict is not null)
        {
            body.AppendLine();
            body.AppendLine($"## {ContinueWithoutResolutionConflictHeading}");
            body.AppendLine();
            body.AppendLine(withoutResolutionConflict);
        }

        body.AppendLine();
        body.AppendLine("## What the agent assumed");
        body.AppendLine();

        if (assumptions.Count == 0)
        {
            body.AppendLine("It recorded nothing that it had to guess at.");
        }
        else
        {
            body.AppendLine(
                "An unattended agent is never allowed to stop and ask a question, so it is told at "
                + "every step to write down whatever the card left it to decide. This is that list, "
                + "read back out of its own commits. It is the part worth reading before the diff.");
            body.AppendLine();

            foreach (var assumption in assumptions)
            {
                body.AppendLine($"- {assumption}");
            }
        }

        // GitHub deletes the branch at merge but keeps pull/<n>/head, so that is where it is read from
        // once the pull request exists.
        var head = run.PullRequestNumber is { } pullRequest ? $"pull/{pullRequest}/head" : run.Branch;
        var logged = run.PullRequestNumber is null ? run.Branch : "FETCH_HEAD";

        body.AppendLine();
        body.AppendLine("## Reading it back");
        body.AppendLine();
        body.AppendLine(
            $"{size.Describe()}, on `{head}`, cut from `{baseBranch}` at `{run.BaseCommit![..7]}`.");
        body.AppendLine();
        body.AppendLine(
            "Every commit carries structured trailers — the run, the step, the card, the agent and "
            + "the outcome — so the history is queryable with git alone:");
        body.AppendLine();
        body.AppendLine("```");

        if (run.PullRequestNumber is not null)
        {
            body.AppendLine($"git fetch origin {head}");
        }

        body.AppendLine(
            $"git log {run.BaseCommit[..7]}..{logged} --first-parent --format='%(trailers:only=true,unfold=true)'");
        body.AppendLine("```");

        // The run itself, for a computer that has no record of it. An HTML comment, so GitHub shows
        // the readable account above and not this.
        return Fitted(body.ToString(), Environment.NewLine + runBlock + Environment.NewLine);
    }

    /// <summary>
    /// The account and the run block, cut to what GitHub takes: step sentences are not bounded, and
    /// a description GitHub refuses fails the landing. A block up to <see cref="MaxBlockLength"/> is
    /// kept and the account cut to make room; a bigger one is left out first.
    /// </summary>
    public static string Fitted(string account, string block)
    {
        if (account.Length + block.Length <= MaxBodyLength)
        {
            return account + block;
        }

        if (block.Length > MaxBlockLength)
        {
            block = "";

            if (account.Length <= MaxBodyLength)
            {
                return account;
            }
        }

        var cut = Environment.NewLine + Environment.NewLine
            + string.Create(CultureInfo.InvariantCulture, $"*The rest is cut: GitHub takes {MaxBodyLength:N0} characters.*")
            + Environment.NewLine;
        var at = MaxBodyLength - block.Length - cut.Length;

        if (char.IsHighSurrogate(account[at - 1]))
        {
            at--;
        }

        return account[..at] + cut + block;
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
            ? $"- **{Name(step.Name)}** ({RunAgents.Label(run, step)}) — {step.Detail}"
            : $"- **{Name(step.Name)}** — {step.Detail}";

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

            files.Add(await commits.FileAsync(
                directory, commit, StepFiles.PathOf(run, position, step), cancellationToken));
        }

        return files;
    }

    /// <summary>The assumption lines found in the text of a run's step files.</summary>
    private static IReadOnlyList<string> AssumptionsIn(IReadOnlyList<string> files)
    {
        const string label = "Assumptions:";

        var found = new List<string>();

        foreach (var line in files.SelectMany(file => file.Split('\n')))
        {
            var bare = Bare(line);

            if (!bare.StartsWith(label, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var said = bare[label.Length..].Trim(' ', '\t', ':', '*', '-');

            // "Assumptions: none" is the agent answering honestly, and is worth nothing to a
            // reviewer. Only an actual guess is worth carrying to the pull request.
            if (said.Length == 0
                || IsNone(said)
                || found.Contains(said, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            found.Add(said);
        }

        return found;
    }

    private static bool IsNone(string said)
    {
        var bare = said.Trim().TrimEnd('.', '!').Trim();

        return bare.Equals("none", StringComparison.OrdinalIgnoreCase)
            || bare.Equals("no assumptions", StringComparison.OrdinalIgnoreCase)
            || bare.Equals("nothing", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The last review's words as the body's reviewer section shows them: its verdict in bold, its
    /// Must fix list as written, and its Optional list folded away — or one sentence saying why
    /// there is nothing to quote.
    /// </summary>
    /// <remarks>
    /// <b>Public because the body is built more than once.</b> Landing writes it, and the
    /// coordinator rebuilds it after every step while a draft is open (#144); both go through this
    /// one method, so the section a person reads mid-run and the section they read at the end
    /// cannot disagree.
    /// <para>
    /// The state decides the sentence for a review that is not quotable: a review that failed
    /// never had a verdict to show, and one that has not finished has none yet. A review that
    /// succeeded gave one by definition — the step only passes when its reply holds a verdict line
    /// — so words that cannot be read back get their own sentence rather than the failed one's.
    /// </para>
    /// </remarks>
    /// <returns>
    /// Null when the run has no review step, which is a run whose body is exactly what it was
    /// before this section existed.
    /// </returns>
    public static string? ReviewerSection(Run run, string reply)
    {
        if (LastReview(run) is not { } review)
        {
            return null;
        }

        // The step's own sentence, so the pull request and the board agree on why it failed (#217).
        if (review.Step.State == RunStepState.Failed)
        {
            return review.Step.Detail is { Length: > 0 } detail ? detail : ReviewGaveNoVerdict;
        }

        if (review.Step.State != RunStepState.Succeeded)
        {
            return ReviewDidNotRun;
        }

        // A review that succeeded gave a verdict by definition — the step only passes when its
        // reply holds a verdict line — so an empty reply means the words could not be read back, not
        // that the reviewer stayed silent. #149's unsealed commit is the likeliest way to arrive
        // here, and the board already says so on the step; the body must not contradict it.
        return reply.Trim().Length == 0
            ? ReviewNotReadable
            : Quote(reply, EditRanAfter(run, review.Position));
    }

    /// <summary>
    /// The last review's reply, read out of the commit that sealed it, or empty when it has none.
    /// </summary>
    private async Task<string> LastReviewReplyAsync(
        Run run,
        string directory,
        CancellationToken cancellationToken)
    {
        if (LastReview(run) is not { } review
            || review.Step.State != RunStepState.Succeeded
            || review.Step.Commit is not { Length: > 0 } commit)
        {
            return "";
        }

        return await commits.FileAsync(
            directory,
            commit,
            StepFiles.PathOf(run, review.Position, review.Step),
            cancellationToken);
    }

    /// <summary>
    /// The scope observations a run's steps wrote under their own heading, gathered out of each
    /// step's file just as assumptions are.
    /// </summary>
    /// <remarks>
    /// A Review or a Fix writes what it noticed outside the card under <see cref="ScopeNoticeHeading"/>
    /// rather than blocking on it, and the tool carries those words to the pull request and files
    /// nothing. Each heading's lines are one notice, stripped of the heading and its decoration.
    /// </remarks>
    public static IReadOnlyList<string> ScopeNoticesIn(IReadOnlyList<string> files)
    {
        var notices = new List<string>();

        foreach (var file in files)
        {
            var lines = file.Replace("\r\n", "\n").Split('\n');
            var collecting = false;
            var current = new StringBuilder();

            foreach (var raw in lines)
            {
                var line = raw.Trim().TrimEnd('\r');

                if (ScopeHeadingWords(line) is { } onTheHeading)
                {
                    Flush(current, notices);
                    collecting = true;

                    // The heading may carry the notice's first words on its own line.
                    current.Append(onTheHeading);

                    continue;
                }

                if (!collecting)
                {
                    continue;
                }

                // A new famous heading, or the FLAG line that closes a reply, ends the notice: a
                // scope observation sits under its own heading and nowhere else.
                if (IsSectionHeading(line)
                    || Bare(line).StartsWith("FLAG:", StringComparison.OrdinalIgnoreCase))
                {
                    Flush(current, notices);
                    collecting = false;

                    continue;
                }

                if (line.Length > 0)
                {
                    if (current.Length > 0)
                    {
                        current.Append(' ');
                    }

                    current.Append(Bare(line));
                }
            }

            Flush(current, notices);
        }

        return notices;
    }

    /// <summary>
    /// Adds a collected notice to the list, unless it is empty, says there was none, or was already
    /// written in another round.
    /// </summary>
    private static void Flush(StringBuilder current, List<string> notices)
    {
        var notice = current.ToString().Trim();

        current.Clear();

        if (notice.Length == 0
            || IsNone(notice)
            || notices.Contains(notice, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        notices.Add(notice);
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
    /// <see cref="ContinueWithoutResolutionCheckSection"/>.
    /// </remarks>
    public static string? ContinueWithoutResolutionFindingsSection(Run run, string reply)
    {
        if (!LoopRules.PausesOf(run).Any(pause =>
            pause.Loop == RunStepOrigin.ReviewLoop
            && pause.Answer == DecideAnswer.ContinueWithoutResolution))
        {
            return null;
        }

        var mustFix = MustFixFindingsOf(reply);

        if (mustFix.Count == 0)
        {
            return null;
        }

        var section = new StringBuilder();

        foreach (var line in mustFix)
        {
            section.AppendLine(line);
        }

        // A Fix that ran after this review may already have addressed some of what is listed, and
        // leaving that unsaid would read as though every finding still stood.
        if (LastReview(run) is { } review && EditRanAfter(run, review.Position))
        {
            section.AppendLine();
            section.AppendLine(EditAfterReview);
        }

        return section.ToString().TrimEnd();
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

        section.AppendLine(
            laterPassed ? ContinueWithoutResolutionCheckLeadLaterPassed : ContinueWithoutResolutionCheckLead);
        section.AppendLine();

        if (check.Trim().Length == 0)
        {
            section.AppendLine(ContinueWithoutResolutionCheckUnreadable);

            return section.ToString().TrimEnd();
        }

        // GitHub refuses a body over 65,536 characters and a Check's reply is not length-bounded, so
        // it is cut the same way a review is.
        var text = check.Length <= MaxReviewLength
            ? check
            : check[..MaxReviewLength] + "\n\n(...truncated)";

        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            section.AppendLine($"> {line.TrimEnd('\r')}");
        }

        return section.ToString().TrimEnd();
    }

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
    /// The Check directly before the last check decision a person continued without resolution,
    /// with its position, or null when there is no such decision or no Check before it.
    /// </summary>
    private static (int Position, RunStep Step)? LastContinueWithoutResolutionCheck(Run run) =>
        LastContinueWithoutResolutionCheckDecision(run) is { } decision
        && decision - 1 >= 0
        && run.Steps[decision - 1].Kind == RunStepKind.Check
            ? (decision - 1, run.Steps[decision - 1])
            : null;

    /// <summary>
    /// The position of the last check decision a person continued without resolution, or null when
    /// there is none.
    /// </summary>
    private static int? LastContinueWithoutResolutionCheckDecision(Run run) =>
        LoopRules.PausesOf(run)
            .LastOrDefault(pause => pause.Loop == RunStepOrigin.CheckLoop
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

        return await commits.FileAsync(
            directory,
            commit,
            StepFiles.PathOf(run, check.Position, check.Step),
            cancellationToken);
    }

    /// <summary>The open Must fix findings of a review's reply, for the run block to carry.</summary>
    internal static IReadOnlyList<string> MustFixFindingsIn(string reply) => MustFixFindingsOf(reply);

    /// <summary>The open Must fix findings of a review's reply, as they were written.</summary>
    /// <remarks>
    /// Only the findings themselves, and only when there are any: the "Must fix:" heading is left
    /// off, "none" is read as no findings, and the list stops at the Optional heading — or at the
    /// flag or the scope note or the assumptions, when a reply closed with those and no Optional.
    /// A clean reply ("PASS … Must fix: none") therefore yields nothing, and the pull request shows
    /// no "Continued with open findings" heading over an empty list.
    /// </remarks>
    private static IReadOnlyList<string> MustFixFindingsOf(string reply)
    {
        var found = new List<string>();
        var inMustFix = false;

        foreach (var raw in reply.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            var bare = Bare(line);

            if (bare.StartsWith("Must fix:", StringComparison.OrdinalIgnoreCase))
            {
                inMustFix = true;

                continue;
            }

            if (!inMustFix)
            {
                continue;
            }

            if (IsOptionalHeading(line)
                || IsAssumptionsLine(line)
                || bare.StartsWith("FLAG:", StringComparison.OrdinalIgnoreCase)
                || IsScopeHeading(line))
            {
                break;
            }

            var finding = line.Trim();

            if (finding.Length == 0 || IsNone(bare))
            {
                continue;
            }

            found.Add(finding);
        }

        return found;
    }

    private static bool IsScopeHeading(string line) => ScopeHeadingWords(line) is not null;

    /// <summary>
    /// The words after a scope heading on the heading's own line, empty when the heading stands
    /// alone, or null when the line is not that heading at all.
    /// </summary>
    private static string? ScopeHeadingWords(string line)
    {
        var bare = Bare(line);

        if (!bare.StartsWith(ScopeNoticeHeading, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rest = bare[ScopeNoticeHeading.Length..];

        // Only the heading itself, or the heading followed by its colon or full stop, is the
        // heading: a sentence that merely begins with the same words is not.
        if (rest.Length > 0 && rest[0] is not (':' or '.'))
        {
            return null;
        }

        return rest.TrimStart(':', '.', ' ').Trim();
    }

    private static bool IsSectionHeading(string line)
    {
        var bare = Bare(line).TrimEnd(':', '.');

        return bare.StartsWith("Must fix", StringComparison.OrdinalIgnoreCase)
            || bare.StartsWith("Optional", StringComparison.OrdinalIgnoreCase)
            || bare.StartsWith("Assumptions", StringComparison.OrdinalIgnoreCase)
            || bare.Equals(ScopeNoticeHeading, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The last step of kind Review that has started, or the last one when none has, with its
    /// position; null when the run has none.
    /// </summary>
    /// <remarks>
    /// A Review the loop has only queued must not hide the findings of the one before it, which is
    /// what a closed draft would otherwise show after the Fix between them failed.
    /// </remarks>
    private static (int Position, RunStep Step)? LastReview(Run run)
    {
        (int Position, RunStep Step)? waiting = null;

        for (var position = run.Steps.Count - 1; position >= 0; position--)
        {
            if (run.Steps[position].Kind != RunStepKind.Review)
            {
                continue;
            }

            if (run.Steps[position].State != RunStepState.Waiting)
            {
                return (position, run.Steps[position]);
            }

            waiting ??= (position, run.Steps[position]);
        }

        return waiting;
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
    /// A review's reply as the section shows it: the verdict line, the Must fix list, and the
    /// Optional list folded into a details block.
    /// </summary>
    private static string Quote(string reply, bool editRanAfter)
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

        var verdictAt = ReviewReply.VerdictLineOf(lines)
            ?? lines.FindIndex(line => line.Trim().Length > 0);

        if (verdictAt < 0)
        {
            return ReviewGaveNoVerdict;
        }

        // Words before the verdict are kept, after the bold line. They hold no open code block: the
        // verdict is never read inside one.
        var preamble = Block(lines, 0, verdictAt);
        var after = lines.GetRange(verdictAt + 1, lines.Count - verdictAt - 1);

        var optionalAt = after.FindIndex(IsOptionalHeading);

        // Everything before the Optional heading is the Must fix part, as written — including any
        // prose the reviewer put before the heading, because this section carries the reviewer's
        // words and dropping some of them would be the one thing it must not do. The assumptions
        // line is dropped wherever it appears: the assumptions section already collects it from
        // every step's file.
        var mustFix = WithFencesClosed(Block(after, 0, optionalAt >= 0 ? optionalAt : after.Count));
        var optional = WithFencesClosed(
            Block(after, optionalAt >= 0 ? optionalAt : after.Count, after.Count));

        var section = new StringBuilder();

        section.AppendLine(Bold(lines[verdictAt]));

        if (preamble.Count > 0)
        {
            section.AppendLine();

            foreach (var line in preamble)
            {
                section.AppendLine(line);
            }
        }

        if (mustFix.Count > 0)
        {
            section.AppendLine();

            foreach (var line in mustFix)
            {
                section.AppendLine(line);
            }
        }

        if (optional.Count > 0)
        {
            section.AppendLine();
            section.AppendLine("<details><summary>Optional findings</summary>");
            section.AppendLine();

            foreach (var line in optional)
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
    /// and the blank lines around the edges.
    /// </summary>
    private static IReadOnlyList<string> Block(IReadOnlyList<string> lines, int from, int to)
    {
        var kept = new List<string>();

        for (var index = from; index < to; index++)
        {
            if (!IsAssumptionsLine(lines[index]))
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

    private static bool IsOptionalHeading(string line) =>
        Bare(line).StartsWith("Optional:", StringComparison.OrdinalIgnoreCase);

    private static bool IsAssumptionsLine(string line) =>
        Bare(line).StartsWith("Assumptions:", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A line without the decoration an agent puts around a label it was asked for: a bullet, a
    /// markdown heading, bold markers, or a combination.
    /// </summary>
    /// <remarks>Internal so <see cref="ReviewReply"/> finds the findings headings by the same rule.</remarks>
    internal static string Bare(string line) =>
        line
            .Replace("**", "")
            .Replace("__", "")
            .TrimStart('-', '*', '#', '>', ' ', '\t')
            .Trim();

    /// <summary>The verdict as the body shows it, bold and without any decoration it arrived in.</summary>
    private static string Bold(string line)
    {
        var bare = Bare(line);
        var markless = ReviewReply.Markless(bare);

        // Only a verdict alone loses its italic or code marks; a longer line keeps its own.
        return Enum.GetNames<ReviewVerdict>().Contains(markless, StringComparer.OrdinalIgnoreCase)
            ? $"**{markless}**"
            : $"**{bare}**";
    }

    private static string Name(string step) => step.ToLowerInvariant();
}
