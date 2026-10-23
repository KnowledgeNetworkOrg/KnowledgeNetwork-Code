using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs.StepRunning;

/// <summary>What the agent is told, the earlier rounds of the review thread included.</summary>
public sealed class StepInstructions(IStepCommits commits, ILogger<StepInstructions> logger)
{
    /// <summary>
    /// The prompt this step sends, gathering the material it needs out of git.
    /// </summary>
    /// <remarks>
    /// Everything a step is handed came from a file out of a commit, so a run restarted between two
    /// steps reads the same words as one that never stopped. A Review step is handed the plan — the
    /// most recent earlier Plan step's file — and the whole change as a diff from the commit the run
    /// started on. A Check step is handed the same plan, so it can run the plan's own proof (#219).
    /// An Edit step directly after a Review answers it, handed the review as the
    /// previous step's words and the same plan — or, when that review left no words, nothing at
    /// all, which the caller turns into a stopped run rather than a prompt. An Edit step directly
    /// after a Check is handed that check's words, and is stopped the same way when there are none.
    /// A Review or Fix the review loop inserted is also handed the loop's earlier rounds, and a
    /// Review the workflow wrote the nearest earlier Review. A Review of the review block is handed
    /// every Fix since the block's reviews last ran, never its partner's words, and its partner's
    /// Review does not end that walk, so both reviewers of a round, a sign-off round's second
    /// reviewer included, are handed the same Fixes; a second reviewer is handed no earlier rounds
    /// at all, and a Fix after a round with two reviewers is handed both reviews (ADR-013 §4, §5).
    /// Every other step is handed the nearest earlier agent step's file, and nothing when there is
    /// none. Every step, whatever its kind, is also handed what the person said at the nearest
    /// earlier gate, in a slot of its own: the agent step's slot is labelled as the plan for an
    /// Edit, so the answer put there would replace the plan rather than sit beside it.
    /// </remarks>
    /// <returns>
    /// The prompt, and whether this step answers a review or a check that left no words for it to
    /// answer.
    /// </returns>
    internal async Task<(string Prompt, bool NothingToAnswer)> PromptAsync(
        Run run,
        int position,
        TaskBrief brief,
        string directory,
        RunStepKind? afterAgentStep,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? conflicted = null)
    {
        var step = run.Steps[position];

        // The nearest earlier agent step, except that a Fix answering a review skips an added Fix
        // between them (see <see cref="AnsweredBy"/>). A person's step is not searched for here on
        // purpose; it has its own lookup below. A plan step is handed no agent step's words, so it
        // does not even ask.
        var handed = AnsweredBy(run, position);

        // #99's lookup, one performer over: the nearest earlier step a person performed whose answer
        // is still their latest word. Only that gate's answer is handed on as the person's answer,
        // never an older gate's beside it or in its place, except the earlier askings of a pause
        // asked again. An older decision in the review loop is still in the thread, labelled as
        // what was said then.
        var (gate, answer, askings) = await LatestPersonWordAsync(run, position, directory, cancellationToken);

        // A Resolve is handed the files the base merge conflicted in and nothing else: it resolves
        // conflicts, it does not answer a review or fix a check.
        if (conflicted is not null)
        {
            return (
                AgentPrompts.For(step.Kind, brief, new AgentPrompts.PromptInput(
                    "",
                    AfterAgentStep: afterAgentStep,
                    Answer: answer,
                    Conflicted: conflicted)),
                false);
        }

        var previous = "";

        // A Review of the review block is handed every Fix since the block's reviews last ran, not
        // only the last (ADR-013 §5); without one it is handed the last Fix or the Edit, as `handed`.
        var fixes = FixesSinceReviews(run, position);
        var handedAt = new HashSet<int>(fixes.Select(fix => fix.Position));

        if (handed is { } alsoHanded)
        {
            handedAt.Add(alsoHanded.Position);
        }

        handedAt.UnionWith(askings);

        if (step.Kind != RunStepKind.Plan && fixes.Count > 0)
        {
            previous = await FixWordsAsync(run, fixes, directory, cancellationToken);
        }
        else if (step.Kind != RunStepKind.Plan && handed is { } previousStep)
        {
            previous = previousStep.Step.Commit is { Length: > 0 }
                ? await WordsOfAsync(run, previousStep.Step, directory, cancellationToken)
                : "";
        }

        // An ordinary step takes the words as they are. A fix never sees the placeholder: when the
        // review it answers left nothing behind, the caller stops the run rather than sending it.
        var handedOver = previous.Length > 0 ? previous : "(No words from the step before this one.)";

        var answeringReview = step.Kind == RunStepKind.Edit && afterAgentStep == RunStepKind.Review;

        if (step.Kind == RunStepKind.Edit && afterAgentStep == RunStepKind.Check)
        {
            return (
                AgentPrompts.For(
                    step.Kind,
                    brief,
                    new AgentPrompts.PromptInput(
                        handedOver,
                        AfterAgentStep: afterAgentStep,
                        Answer: answer,
                        Findings: FindingsLedger.ForStep(run, position),
                        ReviewFollows: LoopRules.ReviewFollows(run, step))),
                previous.Length == 0);
        }

        // A Check is handed the plan so it can run the plan's own proof, not only the build and
        // suite (#219). It is still an ordinary lookup, so a run restarted before it reads the same
        // words.
        if (step.Kind == RunStepKind.Check)
        {
            var checkPlan = await PlanAsync(run, position, directory, cancellationToken);

            return (
                AgentPrompts.For(
                    step.Kind,
                    brief,
                    new AgentPrompts.PromptInput(
                        previous,
                        checkPlan.Length > 0 ? checkPlan : "(No plan was recorded for this run.)",
                        AfterAgentStep: afterAgentStep,
                        Answer: answer)),
                false);
        }

        if (step.Kind != RunStepKind.Review && !answeringReview)
        {
            return (
                AgentPrompts.For(
                    step.Kind,
                    brief,
                    new AgentPrompts.PromptInput(previous, AfterAgentStep: afterAgentStep, Answer: answer)),
                false);
        }

        var plan = await PlanAsync(run, position, directory, cancellationToken);

        // A Fix after a round with two reviewers answers both, so it is handed the partner's words
        // beside the review's, and the thread repeats neither.
        IReadOnlyList<AgentPrompts.ThreadEntry>? bothReviewers = null;
        var partnerWords = "";

        if (answeringReview
            && handed is { } answered
            && answered.Step.Kind == RunStepKind.Review
            && LoopRules.PartnerOf(run, answered.Position) is { } answeredPartner)
        {
            var partner = run.Steps[answeredPartner];

            partnerWords = partner.Commit is { Length: > 0 }
                ? await WordsOfAsync(run, partner, directory, cancellationToken)
                : "";
            bothReviewers = ReviewersInOrder(answered.Step, previous, partner, partnerWords);
            handedAt.Add(answeredPartner);
        }

        // A reviewer is never handed its partner's words, whichever of the two ran first in the list.
        if (step.Kind == RunStepKind.Review && LoopRules.PartnerOf(run, position) is { } reviewPartner)
        {
            handedAt.Add(reviewPartner);
        }

        // The second reviewer is handed a summary of the history, never the thread (ADR-013 §4).
        var secondReviewer = step is { Kind: RunStepKind.Review, ReviewerRole: ReviewerRole.Second };

        // The loop's earlier rounds. The steps handed over as the previous step's words, and the
        // gate's answer, already travel under headings of their own, and carrying the same text
        // twice would pay for it twice and describe it two contradictory ways.
        IReadOnlyList<AgentPrompts.ThreadEntry> thread = [];

        if (!secondReviewer)
        {
            thread = await ThreadAsync(
                run,
                position,
                handedAt,
                answer.Length > 0 ? gate?.Position : null,
                directory,
                cancellationToken);
        }

        if (answeringReview)
        {
            var reviewOwned = handed is { Step: { Kind: RunStepKind.Review } review }
                && LoopRules.OwnerOf(review)?.Name == RunStepOrigin.ReviewLoop;

            return (
                AgentPrompts.For(step.Kind, brief, new AgentPrompts.PromptInput(
                    handedOver,
                    plan.Length > 0 ? plan : "(No plan was recorded for this run.)",
                    AfterAgentStep: afterAgentStep,
                    Thread: thread,
                    Answer: answer,
                    Findings: reviewOwned ? FindingsLedger.ForStep(run, position) : null,
                    Level: ReviewLevels.Of(run),
                    BothReviewers: bothReviewers)),
                previous.Length == 0 && partnerWords.Length == 0);
        }

        var change = run.BaseCommit is { } started
            ? await commits.DiffAsync(directory, started, cancellationToken)
            : null;

        var reviewFindings = LoopRules.OwnerOf(step)?.Name == RunStepOrigin.ReviewLoop
            ? FindingsLedger.ForStep(run, position)
            : null;

        return (
            AgentPrompts.For(step.Kind, brief, new AgentPrompts.PromptInput(
                handedOver,
                plan.Length > 0 ? plan : "(No plan was recorded for this run.)",
                change switch
                {
                    null => "(The commit this run started from is unknown, so the change could not be"
                        + " listed — read the working copy directly.)",
                    "" => "(Nothing has changed since this run started.)",
                    _ => change,
                },
                afterAgentStep,
                thread,
                answer,
                Findings: reviewFindings,
                SecondReviewer: secondReviewer)),
            false);
    }

    /// <summary>
    /// The two reviews a Fix answers, the reviewer's first and the second reviewer's after it, each
    /// labelled with its role.
    /// </summary>
    private static IReadOnlyList<AgentPrompts.ThreadEntry> ReviewersInOrder(
        RunStep answered, string answeredWords, RunStep partner, string partnerWords)
    {
        var reviews = new[] { (Step: answered, Words: answeredWords), (Step: partner, Words: partnerWords) };

        return reviews
            .OrderBy(review => review.Step.ReviewerRole == ReviewerRole.Second ? 1 : 0)
            .Select(review => new AgentPrompts.ThreadEntry(
                review.Step.ReviewerRole == ReviewerRole.Second ? "the second reviewer" : "the reviewer",
                review.Words.Length > 0 ? review.Words : "(This reviewer left no words.)"))
            .ToList();
    }

    /// <summary>
    /// The earlier steps of the review loop this step belongs to, oldest first, each labelled and
    /// read out of the commit that sealed it (#212). Empty when there are none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A step the review loop added walks back through the steps the loop added before it — every
    /// Fix, Review and decision, and in the review block every Check and test Fix too — and stops at
    /// the first step it did not, which is taken too when
    /// it is the Review that started the loop. A step the workflow wrote is no round of any loop,
    /// so the walk does not start, and the next loop down a list a person wrote begins a thread of
    /// its own.
    /// </para>
    /// <para>
    /// A Review the workflow wrote is handed the nearest earlier Review instead, as it always was,
    /// so a list a person wrote with two Reviews in it still has its second restate the first. As
    /// before, a Review that left no commit is not handed at all.
    /// </para>
    /// <para>
    /// A thread of nothing but a decision says nothing new: its answer, if any, is handed above,
    /// and a step that runs at all was continued. It is handed as no thread at all, so the loop's
    /// first Fix after a decision on the workflow's own review keeps the first round's prompt.
    /// </para>
    /// <para>
    /// Every step stays a fresh session (ADR-008 §5–6): this is a file the tool assembles from the
    /// run's sealed files, final replies only, never a session carried on.
    /// </para>
    /// </remarks>
    /// <param name="handed">The steps whose words this step is handed beside the thread; left out.</param>
    /// <param name="gate">The gate whose answer this step is handed; its words are not repeated.</param>
    private async Task<IReadOnlyList<AgentPrompts.ThreadEntry>> ThreadAsync(
        Run run,
        int position,
        IReadOnlySet<int> handed,
        int? gate,
        string directory,
        CancellationToken cancellationToken)
    {
        var step = run.Steps[position];
        var earlier = new List<(int Position, RunStep Step)>();

        if (step.Origin == RunStepOrigin.ReviewLoop)
        {
            var walk = position - 1;

            // A locked-files or judge's decision between two of the loop's steps is not part of the thread.
            for (; walk >= 0 && run.Steps[walk].Origin is RunStepOrigin.ReviewLoop or RunStepOrigin.LockedFiles or RunStepOrigin.ConflictJudge; walk--)
            {
                if (run.Steps[walk].Origin == RunStepOrigin.ReviewLoop)
                {
                    earlier.Insert(0, (walk, run.Steps[walk]));
                }
            }

            if (walk >= 0 && run.Steps[walk].Kind == RunStepKind.Review)
            {
                earlier.Insert(0, (walk, run.Steps[walk]));
            }
        }
        else if (step.Kind == RunStepKind.Review
            && LastBefore(run, position, before => before.Kind == RunStepKind.Review) is { } reviewed
            && reviewed.Step.Commit is { Length: > 0 })
        {
            earlier.Add(reviewed);
        }

        var entries = earlier.Where(entry => !handed.Contains(entry.Position)).ToList();

        if (entries.All(entry => entry.Step.Performer == RunPerformer.Person))
        {
            return [];
        }

        var thread = new List<AgentPrompts.ThreadEntry>();
        var pauses = LoopRules.PausesOf(run);

        foreach (var (at, said) in entries)
        {
            thread.Add(new AgentPrompts.ThreadEntry(
                LabelOf(said, pauses.FirstOrDefault(pause => pause.Position == at)?.Answer),
                at == gate
                    ? "(Handed to you above, as the person's answer.)"
                    : await ThreadWordsAsync(run, at, said, directory, cancellationToken)));
        }

        return thread;
    }

    /// <summary>Which step of the loop an entry in the thread was, as the agent reads it.</summary>
    private static string LabelOf(RunStep step, DecideAnswer? answer) => step switch
    {
        { Kind: RunStepKind.Approve } =>
            $"Decision after round {step.Round ?? 0}"
            + answer switch
            {
                DecideAnswer.ContinueWithFeedback => ": the person chose Continue with feedback",
                DecideAnswer.ContinueWithoutResolution => ": the person chose Continue without resolution",
                _ => "",
            },
        { Origin: RunStepOrigin.Workflow, Kind: RunStepKind.Review } => "Review, round 0 (the workflow's own)",
        { Kind: RunStepKind.Review, ReviewerRole: ReviewerRole.Second } =>
            $"Review (second reviewer), round {step.Round ?? 0}",
        { Kind: RunStepKind.Review } => $"Review, round {step.Round ?? 0}",
        { Kind: RunStepKind.Edit } => $"Fix, round {step.Round ?? 0}",
        _ => $"{step.Kind}, round {step.Round ?? 0}",
    };

    /// <summary>
    /// An earlier step's words for the thread, or one sentence saying why there are none.
    /// </summary>
    /// <remarks>
    /// <b>Never throws</b>, except when the step is being cancelled: reading never blocks a step
    /// (#153), and a thread missing one entry's words is still worth handing on.
    /// <para>
    /// A file that is not in its commit reads as nothing rather than throwing
    /// (<see cref="IStepCommits.FileAsync"/>). An agent's file is never empty — a silent agent's
    /// says so — so nothing from one is a lost file, logged and named as one. A person may answer
    /// with nothing, so nothing from a decision is their answer.
    /// </para>
    /// </remarks>
    private async Task<string> ThreadWordsAsync(
        Run run,
        int position,
        RunStep step,
        string directory,
        CancellationToken cancellationToken)
    {
        if (step.Commit is not { Length: > 0 })
        {
            return "(This step left no words.)";
        }

        try
        {
            var words = await WordsOfAsync(run, step, directory, cancellationToken);

            if (words.Length > 0)
            {
                return words;
            }

            if (step.Performer == RunPerformer.Person)
            {
                return "(The person gave no words.)";
            }

            return Unreadable(null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Unreadable(ex);
        }

        string Unreadable(Exception? ex)
        {
            logger.LogWarning(
                ex,
                "Run {RunId} could not read {Step}'s words for the review thread; it is handed on without them",
                run.Id,
                step.Name);

            return "(Its words could not be read.)";
        }
    }

    /// <summary>
    /// The nearest earlier step that matches, with its position, or null when there is none.
    /// </summary>
    /// <remarks>
    /// The position travels with the step because the position, not the name, is what identifies a
    /// step — two steps in one run can share a name (ADR-004) — and it is half of the step's file
    /// name.
    /// </remarks>
    private static (int Position, RunStep Step)? LastBefore(
        Run run,
        int position,
        Func<RunStep, bool> matches)
    {
        for (var earlier = position - 1; earlier >= 0; earlier--)
        {
            if (matches(run.Steps[earlier]))
            {
                return (earlier, run.Steps[earlier]);
            }
        }

        return null;
    }

    /// <summary>
    /// The most recent earlier Plan step's words, read out of the commit that sealed its file, or
    /// nothing when there is no such plan or its commit could not be written. An older plan is not
    /// this run's plan, and its words would be presented as though it were.
    /// </summary>
    /// <remarks>
    /// Shared by a Review, a Fix and a Check: all three judge or run the change against the plan,
    /// and all three must read the same one. A Check is handed it so it can run the plan's own
    /// proof (#219); a Review and a Fix always were.
    /// </remarks>
    private async Task<string> PlanAsync(
        Run run,
        int position,
        string directory,
        CancellationToken cancellationToken)
    {
        if (LastBefore(run, position, earlier => earlier.Kind == RunStepKind.Plan) is not { } planned)
        {
            return "";
        }

        return planned.Step.Commit is { Length: > 0 }
            ? await WordsOfAsync(run, planned.Step, directory, cancellationToken)
            : "";
    }

    /// <summary>
    /// The earlier agent step an Edit step answers, and the one whose words it is handed. For every
    /// other kind this is simply the nearest earlier agent step.
    /// </summary>
    /// <remarks>
    /// Normally a fix sits directly after the Review it answers, so the nearest earlier agent step
    /// <em>is</em> the Review. A Fix that raised a flag and was continued from breaks that:
    /// the new Fix is inserted after the flagging Fix, so the nearest earlier agent step is that
    /// Fix — itself a Fix, an Edit the review loop added — while the Review the new Fix must still
    /// answer, and whose Must fix findings it must still be handed, sits one step further back. Only
    /// an added Fix is skipped for that reason: a workflow Edit is never skipped, so a workflow Edit
    /// directly after a Review still answers that Review.
    /// <para>
    /// A Review of the review block answers the change and not the Check before it, so it passes over
    /// the block's Checks to the nearest Fix or Edit: its first review covers the whole change,
    /// every test Fix included. It passes over the block's Reviews too: a second reviewer sits just
    /// after its partner, whose words it is never handed (ADR-013 §5). A test Fix still answers its
    /// Check.
    /// </para>
    /// </remarks>
    internal static (int Position, RunStep Step)? AnsweredBy(Run run, int position)
    {
        var step = run.Steps[position];
        var answers = step.Kind == RunStepKind.Edit;
        var reviewsTheChange = step is { Kind: RunStepKind.Review, BlockPart: not null };

        return LastBefore(
            run,
            position,
            earlier => earlier.Performer == RunPerformer.Agent
                && !(answers && earlier is { Kind: RunStepKind.Edit, Origin: not RunStepOrigin.Workflow })
                && !(reviewsTheChange
                    && earlier is { Kind: RunStepKind.Check or RunStepKind.Review, BlockPart: not null }));
    }

    /// <summary>
    /// Every Fix since the review block's reviews last ran, oldest first with their positions: test
    /// Fixes included, and before the block's first review every Fix since the run's Edit. Empty for
    /// any step but a Review of the block, and for one with no Fix before it at all.
    /// </summary>
    /// <remarks>
    /// The walk stops at the block's last Review that is not the step's partner, and at the Edit the
    /// workflow wrote, which a Review with no Fix before it is handed instead (see
    /// <see cref="AnsweredBy"/>). The partner is stepped over, so the two reviewers of a round are
    /// handed the same Fixes whichever of them ran first, and a sign-off round's second reviewer is
    /// handed the Fixes its partner was. A Resolve is no Fix.
    /// </remarks>
    internal static IReadOnlyList<(int Position, RunStep Step)> FixesSinceReviews(Run run, int position)
    {
        if (run.Steps[position] is not { Kind: RunStepKind.Review, BlockPart: not null })
        {
            return [];
        }

        var fixes = new List<(int Position, RunStep Step)>();
        var partner = LoopRules.PartnerOf(run, position);

        for (var at = position - 1; at >= 0; at--)
        {
            var earlier = run.Steps[at];

            if (at == partner)
            {
                continue;
            }

            if (earlier is { Kind: RunStepKind.Review, BlockPart: not null }
                || earlier is { Kind: RunStepKind.Edit, Origin: RunStepOrigin.Workflow })
            {
                break;
            }

            if (earlier.Kind == RunStepKind.Edit && !LoopRules.IsResolve(earlier))
            {
                fixes.Insert(0, (at, earlier));
            }
        }

        return fixes;
    }

    /// <summary>
    /// The words of the Fixes a Review is handed: the one Fix's as they are, or each of several under
    /// its own label, oldest first.
    /// </summary>
    /// <remarks>
    /// When the whole is longer than the prompt carries, each of several is cut to its share, so a
    /// long older Fix never pushes the newest one out; when it fits, none is cut.
    /// </remarks>
    private async Task<string> FixWordsAsync(
        Run run,
        IReadOnlyList<(int Position, RunStep Step)> fixes,
        string directory,
        CancellationToken cancellationToken)
    {
        if (fixes.Count == 1)
        {
            return fixes[0].Step.Commit is { Length: > 0 }
                ? await WordsOfAsync(run, fixes[0].Step, directory, cancellationToken)
                : "";
        }

        var said = new List<string>();

        foreach (var (at, fix) in fixes)
        {
            said.Add(await ThreadWordsAsync(run, at, fix, directory, cancellationToken));
        }

        // Room kept in each share for the entry's label and the cut's note.
        var share = Math.Max(AgentPrompts.MaxBodyLength / fixes.Count - 200, 200);
        var fits = said.Sum(words => words.Length) + fixes.Count * 200 <= AgentPrompts.MaxBodyLength;
        var entries = new List<string>();

        foreach (var ((_, fix), whole) in fixes.Zip(said))
        {
            var words = fits ? whole : AgentPrompts.Trim(whole, share);

            entries.Add($"""
                <entry step="{LabelOf(fix, null)}">
                {words}
                </entry>
                """);
        }

        return string.Join(Environment.NewLine, entries);
    }

    /// <summary>
    /// The nearest earlier step a person performed whose answer is still their latest word, and that
    /// answer, or null and nothing when there is no such step.
    /// </summary>
    /// <remarks>
    /// A decision the person answered Continue without resolution with no words is skipped: it
    /// accepts the run as it is rather than saying anything, so the step keeps the gate before it as
    /// the person's latest word. Every other answer — an ordinary gate's, even a wordless one, and a
    /// Continue with feedback's — stops the walk, because the person did say something there.
    /// <para>
    /// A pause asked again is the one exception to "only the latest gate": its first answer settled
    /// the questions the judge did not press, so the words of every earlier asking come with it,
    /// each under its pause, oldest first, and their positions are returned so the thread leaves
    /// them out (ADR-014, addendum of 2026-10-14).
    /// </para>
    /// </remarks>
    private async Task<((int Position, RunStep Step)? Gate, string Words, IReadOnlyList<int> Earlier)> LatestPersonWordAsync(
        Run run,
        int position,
        string directory,
        CancellationToken cancellationToken)
    {
        for (var at = position - 1; at >= 0; at--)
        {
            var earlier = run.Steps[at];

            // A locked-files decision stored before concerns is about which files the run keeps, not
            // about the work; one carrying concerns is a pause like any other, and its words reach
            // the steps after it.
            if (earlier.Performer != RunPerformer.Person
                || (earlier is { Origin: RunStepOrigin.LockedFiles, Concerns: null }))
            {
                continue;
            }

            var words = await AnswerAsync(run, (at, earlier), directory, cancellationToken);

            // A pause carrying only held files, answered with no words, says nothing about the work,
            // so the words of the decision before it still reach this step.
            if ((earlier is { Kind: RunStepKind.Approve, Decision: DecideAnswer.ContinueWithoutResolution }
                    || earlier.Origin == RunStepOrigin.LockedFiles)
                && words.Length == 0)
            {
                continue;
            }

            var askings = LoopRules.AskedAgainFrom(run, at);

            if (askings.Count == 0)
            {
                return ((at, earlier), words, []);
            }

            var all = await AskingsWordsAsync(run, askings, at, words, directory, cancellationToken);

            return ((at, earlier), all, askings);
        }

        return (null, "", []);
    }

    /// <summary>
    /// The words of every earlier asking of a pause and of the pause itself, each under its pause
    /// and oldest first; the latest words alone when no earlier asking said anything.
    /// </summary>
    private async Task<string> AskingsWordsAsync(
        Run run,
        IReadOnlyList<int> askings,
        int latest,
        string latestWords,
        string directory,
        CancellationToken cancellationToken)
    {
        var said = new List<string>();

        foreach (var (asking, index) in askings.Select((asking, index) => (asking, index)))
        {
            var words = await AnswerAsync(run, (asking, run.Steps[asking]), directory, cancellationToken);

            if (words.Length > 0)
            {
                said.Add($"Pause {asking + 1}{(index == 0 ? "" : ", asked again")}:{Environment.NewLine}{words}");
            }
        }

        if (said.Count == 0)
        {
            return latestWords;
        }

        if (latestWords.Length > 0)
        {
            said.Add($"Pause {latest + 1}, asked again:{Environment.NewLine}{latestWords}");
        }

        return string.Join(Environment.NewLine + Environment.NewLine, said);
    }

    /// <summary>
    /// What a person said at a gate, read whole out of the commit that sealed its file, or nothing
    /// when there was no gate before this step or its answer was never sealed.
    /// </summary>
    /// <remarks>
    /// <b>Never throws</b>, except when the step is being cancelled. Reading never blocks a step
    /// (#153): an answer that could not be read is logged, and the step runs without it rather
    /// than failing over words it was only being handed. An empty answer is not a failed read —
    /// a person may send one — so it is handed on as nothing, without a warning.
    /// </remarks>
    private async Task<string> AnswerAsync(
        Run run,
        (int Position, RunStep Step)? gate,
        string directory,
        CancellationToken cancellationToken)
    {
        if (gate is not { } answered || answered.Step.Commit is not { Length: > 0 })
        {
            return "";
        }

        try
        {
            return await WordsOfAsync(run, answered.Step, directory, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Run {RunId} could not read the answer given at {Step}; the step runs without it",
                run.Id,
                answered.Step.Name);

            return "";
        }
    }

    /// <summary>An earlier step's words, read out of the commit that sealed its file.</summary>
    private async Task<string> WordsOfAsync(
        Run run,
        RunStep step,
        string directory,
        CancellationToken cancellationToken) =>
        StepFiles.WithoutFindings(await commits.FileAsync(
            directory, step.Commit!, StepFiles.PathOf(run, step.Id, step), cancellationToken));
}
