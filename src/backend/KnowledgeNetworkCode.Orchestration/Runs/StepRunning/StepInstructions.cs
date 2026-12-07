using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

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
    /// <para>
    /// A Resolve is also handed the history of both sides of the merge it is resolving, for the
    /// files it conflicted in, and the run's earlier findings. A Land loop's reviewers are handed
    /// each Resolve's own history inside its block, and they and the Land loop's Fix after its
    /// review are handed the earlier findings. An earlier finding is history rather than something
    /// the step may answer: no button takes its id.
    /// </para>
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
        StepAssignment assignment,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? conflicted = null)
    {
        var step = run.Steps[position];

        // The step this one answers, except that a Fix answering a review skips an added Fix
        // between them (see <see cref="StepAssignment.AnsweredBy"/>). A person's step is not
        // searched for here on purpose; it has its own lookup below.
        var handed = assignment.Answered;

        // #99's lookup, one performer over: the nearest earlier step a person performed whose answer
        // is still their latest word. Only that gate's answer is handed on as the person's answer,
        // never an older gate's beside it or in its place, except the earlier askings of a pause
        // asked again. An older decision in the review loop is still in the thread, labelled as
        // what was said then.
        var (gate, answer, askings) = await LatestPersonWordAsync(run, position, directory, cancellationToken);

        // A Review of the review block is handed every Fix since the block's reviews last ran, not
        // only the last (ADR-013 §5); without one it is handed the last Fix or the Edit, as `handed`.
        // The Land loop's review is handed the Land loop's own steps instead.
        var fixes = FixesSinceReviews(run, position);
        var landSteps = LandReviewSteps(run, position);
        var words = landSteps.Count > 0 ? landSteps : fixes;
        var handedAt = new HashSet<int>(fixes.Select(fix => fix.Position));

        if (handed is { } alsoHanded)
        {
            handedAt.Add(alsoHanded.Position);
        }

        handedAt.UnionWith(askings);

        async Task<string> WordsBeforeAsync()
        {
            if (words.Count > 0)
            {
                return await FixWordsAsync(run, words, directory, cancellationToken);
            }

            return handed is { } previousStep
                ? previousStep.Step.Commit is { Length: > 0 }
                    ? await WordsOfAsync(run, previousStep.Step, directory, cancellationToken)
                    : ""
                : "";
        }

        // An ordinary step takes the words as they are. A fix never sees the placeholder: when the
        // review it answers left nothing behind, the caller stops the run rather than sending it.
        static string HandedOver(string previous) =>
            previous.Length > 0 ? previous : "(No words from the step before this one.)";

        switch (assignment.Role)
        {
            case StepRole.Plan:
                return (
                    AgentPrompts.For(StepRole.Plan, brief, new AgentPrompts.PromptInput("", Answer: answer)),
                    false);

            case StepRole.Change:
                return (
                    AgentPrompts.For(
                        StepRole.Change,
                        brief,
                        new AgentPrompts.PromptInput(await WordsBeforeAsync(), Answer: answer)),
                    false);

            case StepRole.FixCheck:
            {
                var previous = await WordsBeforeAsync();

                return (
                    AgentPrompts.For(
                        StepRole.FixCheck,
                        brief,
                        new AgentPrompts.PromptInput(
                            HandedOver(previous),
                            Answer: answer,
                            Findings: FindingsLedger.ForStep(run, position),
                            ReviewFollows: LoopRules.ReviewFollows(run, step))),
                    previous.Length == 0);
            }

            case StepRole.FixReview:
            {
                var previous = await WordsBeforeAsync();
                var plan = await PlanAsync(run, position, directory, cancellationToken);
                var earlier = FindingsLedger.EarlierFor(run, position);

                // A Fix after a round with two reviewers answers both, so it is handed the partner's
                // words beside the review's, and the thread repeats neither.
                IReadOnlyList<AgentPrompts.ThreadEntry>? bothReviewers = null;
                var partnerWords = "";

                if (handed is { } answered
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

                // The loop's earlier rounds. The steps handed over as the previous step's words, and
                // the gate's answer, already travel under headings of their own, and carrying the
                // same text twice would pay for it twice and describe it two contradictory ways.
                var thread = await ThreadAsync(
                    run,
                    position,
                    handedAt,
                    answer.Length > 0 ? gate?.Position : null,
                    directory,
                    cancellationToken);

                LogHanded(run, step, 0, 0, earlier.Count);

                return (
                    AgentPrompts.For(StepRole.FixReview, brief, new AgentPrompts.PromptInput(
                        HandedOver(previous),
                        plan.Length > 0 ? plan : "(No plan was recorded for this run.)",
                        Thread: thread,
                        Answer: answer,
                        Findings: assignment.KeepsFindings
                            ? FindingsLedger.ForStep(run, position)
                            : null,
                        Level: ReviewLevels.Of(run),
                        BothReviewers: bothReviewers,
                        Earlier: earlier)),
                    previous.Length == 0 && partnerWords.Length == 0);
            }

            case StepRole.Resolve:
            {
                var earlier = FindingsLedger.EarlierFor(run, position);
                var history = await HistoryAsync(
                    run, step, "HEAD", "MERGE_HEAD", conflicted ?? [], directory, cancellationToken);

                LogHanded(run, step, history.First, history.Second, earlier.Count);

                return (
                    AgentPrompts.For(StepRole.Resolve, brief, new AgentPrompts.PromptInput(
                        "",
                        Answer: answer,
                        Conflicted: conflicted ?? [],
                        History: history.Text,
                        Earlier: earlier)),
                    false);
            }

            case StepRole.Check:
            {
                var previous = await WordsBeforeAsync();
                var plan = await PlanAsync(run, position, directory, cancellationToken);

                return (
                    AgentPrompts.For(StepRole.Check, brief, new AgentPrompts.PromptInput(
                        previous,
                        plan.Length > 0 ? plan : "(No plan was recorded for this run.)",
                        Answer: answer)),
                    false);
            }

            case StepRole.Review:
            case StepRole.SecondReview:
            {
                var landReview = step.Origin == RunStepOrigin.LandLoop;
                IReadOnlyList<EarlierFinding> earlier = landReview
                    ? FindingsLedger.EarlierFor(run, position)
                    : [];
                var previous = await WordsBeforeAsync();
                var plan = await PlanAsync(run, position, directory, cancellationToken);
                var change = landReview
                    ? await LandChangeAsync(run, position, earlier.Count, directory, cancellationToken)
                    : run.BaseCommit is { } started
                        ? await commits.DiffAsync(directory, started, cancellationToken)
                        : null;

                // A reviewer is never handed its partner's words, whichever of the two ran first.
                if (LoopRules.PartnerOf(run, position) is { } reviewPartner)
                {
                    handedAt.Add(reviewPartner);
                }

                // The second reviewer is handed a summary of the history, never the thread
                // (ADR-013 §4). The Land loop's review has no block thread to be handed either.
                IReadOnlyList<AgentPrompts.ThreadEntry> thread = [];

                if (assignment.Role == StepRole.Review && !landReview)
                {
                    thread = await ThreadAsync(
                        run,
                        position,
                        handedAt,
                        answer.Length > 0 ? gate?.Position : null,
                        directory,
                        cancellationToken);
                }

                var reviewFindings = assignment.KeepsFindings
                    ? FindingsLedger.ForStep(run, position)
                    : null;

                return (
                    AgentPrompts.For(assignment.Role, brief, new AgentPrompts.PromptInput(
                        HandedOver(previous),
                        plan.Length > 0 ? plan : "(No plan was recorded for this run.)",
                        change switch
                        {
                            null => "(The commit this run started from is unknown, so the change could not be"
                                + " listed — read the working copy directly.)",
                            "" => landReview
                                ? "(The Land loop changed nothing in its steps.)"
                                : "(Nothing has changed since this run started.)",
                            _ => change,
                        },
                        Thread: thread,
                        Answer: answer,
                        Findings: reviewFindings,
                        LandChange: landReview,
                        Earlier: earlier)),
                    false);
            }

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(assignment), assignment.Role, "Only an agent step has a prompt.");
        }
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

            // A locked-files, judge's or outside-card decision between two of the loop's steps is not
            // part of the thread.
            for (; walk >= 0 && run.Steps[walk].Origin is RunStepOrigin.ReviewLoop or RunStepOrigin.LockedFiles or RunStepOrigin.ConflictJudge or RunStepOrigin.OutsideCard; walk--)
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
        { Kind: RunStepKind.Edit } when LoopRules.IsResolve(step) => $"Resolve, round {step.Round ?? 0}",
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
    /// The Land loop's Resolves and Fixes before a Land-loop Review, oldest first, with their
    /// positions. Empty for any other step.
    /// </summary>
    private static IReadOnlyList<(int Position, RunStep Step)> LandReviewSteps(Run run, int position)
    {
        if (run.Steps[position] is not { Kind: RunStepKind.Review, Origin: RunStepOrigin.LandLoop })
        {
            return [];
        }

        var steps = new List<(int Position, RunStep Step)>();

        for (var at = position - 1; at >= 0; at--)
        {
            var earlier = run.Steps[at];

            if (earlier is { Kind: RunStepKind.Edit, Origin: RunStepOrigin.LandLoop, State: RunStepState.Succeeded })
            {
                steps.Insert(0, (at, earlier));
            }
        }

        return steps;
    }

    /// <summary>
    /// One block per Land-loop step that changed something: the step, then its own change. A
    /// Resolve's combined diff is empty when the resolution keeps one side whole, so each Resolve
    /// also carries what it changed compared with each side of its conflicted files.
    /// </summary>
    private async Task<string> LandChangeAsync(
        Run run,
        int position,
        int earlier,
        string directory,
        CancellationToken cancellationToken)
    {
        var blocks = new List<string>();
        var logged = false;

        foreach (var (_, step) in LandReviewSteps(run, position))
        {
            var text = step.Commit is { Length: > 0 } commit
                ? await commits.CommitChangeAsync(directory, commit, cancellationToken)
                : "";

            if (LoopRules.IsResolve(step))
            {
                var (block, read) = await ResolveBlockAsync(
                    run, step, run.Steps[position], text, earlier, directory, cancellationToken);

                blocks.Add(block);
                logged |= read;

                continue;
            }

            blocks.Add($"""
                <step name="{step.Name}" round="{step.Round ?? 0}">
                <diff>
                {(text.Length > 0 ? text : "(This step left no change to read.)")}
                </diff>
                </step>
                """);
        }

        if (!logged)
        {
            LogHanded(run, run.Steps[position], 0, 0, earlier);
        }

        return string.Join(Environment.NewLine, blocks);
    }

    /// <summary>
    /// A Resolve's block: the history of the two sides, what the resolution changed compared with
    /// each of them, then git's combined diff. The history and the sides come first because the
    /// whole change is cut at a fixed length from its end, and a resolution that keeps one side
    /// whole has no combined diff.
    /// </summary>
    /// <returns>The block, and whether a history was read for it.</returns>
    private async Task<(string Block, bool Read)> ResolveBlockAsync(
        Run run,
        RunStep step,
        RunStep reviewer,
        string combined,
        int earlier,
        string directory,
        CancellationToken cancellationToken)
    {
        if (step.Commit is not { Length: > 0 } commit)
        {
            return ($"""
                <step name="{step.Name}" round="{step.Round ?? 0}">
                <diff>
                (This Resolve's commit was never written, so its change is not shown.)
                </diff>
                </step>
                """, false);
        }

        IReadOnlyList<string> files = step.ConflictedFiles is { Count: > 0 } recorded ? recorded : [];
        IReadOnlyList<string> sides = files.Count > 0
            ? await commits.MergeSideChangesAsync(directory, commit, files, cancellationToken)
            : [];

        var history = files.Count > 0
            ? await HistoryAsync(run, step, $"{commit}^1", $"{commit}^2", files, directory, cancellationToken)
            : HistoryRead.None;

        if (files.Count > 0)
        {
            LogHanded(run, reviewer, history.First, history.Second, earlier);
        }

        var compared = new List<string>();

        for (var at = 0; at < sides.Count; at++)
        {
            var label = at < MergeHistoryWords.Sides.Length
                ? MergeHistoryWords.Sides[at]
                : $"parent {at + 1}";
            var diff = sides[at].Length > 0
                ? sides[at]
                : "(The resolution is exactly this side's version, on these files.)";

            compared.Add($"""
                <compared-with side="{label}">
                {diff}
                </compared-with>
                """);
        }

        var explanation = combined.Length > 0
            ? combined
            : compared.Count > 0
                ? "(The resolution matches a parent on every conflicted file, or the merge went in "
                    + "cleanly, so git's combined diff is empty. What it changed compared with each "
                    + "side is above.)"
                : "(The resolution left git's combined diff empty, and its conflicted files were not "
                    + "recorded, so what it changed compared with each side is not known.)";

        var sideText = compared.Count == 0
            ? ""
            : string.Join(Environment.NewLine, compared) + Environment.NewLine;

        var historyText = history.Text.Length == 0
            ? ""
            : history.Text + Environment.NewLine;

        return ($"""
            <step name="{step.Name}" round="{step.Round ?? 0}">
            {sideText}{historyText}<diff>
            {explanation}
            </diff>
            </step>
            """, files.Count > 0);
    }

    /// <summary>What one history read answered: the block, or nothing, and each side's commit count.</summary>
    private sealed record HistoryRead(string Text, int First, int Second)
    {
        public static readonly HistoryRead None = new("", 0, 0);
    }

    /// <summary>
    /// The account of a merge's two sides, or the sentence saying it could not be read.
    /// </summary>
    /// <remarks>
    /// <b>Never throws</b>, except when the step is being cancelled: a history that could not be
    /// read is logged, and the step runs without it rather than failing over material it was only
    /// being handed.
    /// </remarks>
    private async Task<HistoryRead> HistoryAsync(
        Run run,
        RunStep step,
        string first,
        string second,
        IReadOnlyList<string> paths,
        string directory,
        CancellationToken cancellationToken)
    {
        if (paths.Count == 0)
        {
            return HistoryRead.None;
        }

        try
        {
            var history = await commits.MergeHistoryAsync(
                directory, first, second, paths, MergeHistoryWords.Newest, cancellationToken);

            return new HistoryRead(
                MergeHistoryWords.Account(history, paths.Count),
                history.First.Commits,
                history.Second.Commits);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Run {RunId} could not read the history of the two sides for {Step}; it is handed on without it",
                run.Id,
                step.Name);

            return new HistoryRead(MergeHistoryWords.Unreadable, 0, 0);
        }
    }

    /// <summary>One line per hand-off of a side's history or the run's earlier findings.</summary>
    private void LogHanded(Run run, RunStep step, int first, int second, int earlier)
    {
        if (first == 0 && second == 0 && earlier == 0)
        {
            return;
        }

        logger.LogInformation(
            "Run {RunId} handed {Step} {First} and {Second} commits from the two sides of its merge and {Earlier} earlier findings",
            run.Id,
            step.Name,
            first,
            second,
            earlier);
    }

    /// <summary>
    /// Every Fix since the review block's reviews last ran, oldest first with their positions: test
    /// Fixes included, and before the block's first review every Fix since the run's Edit. Empty for
    /// any step but a Review of the block, and for one with no Fix before it at all.
    /// </summary>
    /// <remarks>
    /// The walk stops at the block's last Review that is not the step's partner, and at the Edit the
    /// workflow wrote, which a Review with no Fix before it is handed instead (see
    /// <see cref="StepAssignment.AnsweredBy"/>). The partner is stepped over, so the two reviewers of a round are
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

            if (earlier.Performer != RunPerformer.Person)
            {
                continue;
            }

            var words = await AnswerAsync(run, (at, earlier), directory, cancellationToken);

            // A pause carrying only held files or an outside card, answered with no words, says
            // nothing about the work, so the words of the decision before it still reach this step.
            if ((earlier is { Kind: RunStepKind.Approve, Decision: DecideAnswer.ContinueWithoutResolution }
                    || earlier.Origin is RunStepOrigin.LockedFiles or RunStepOrigin.OutsideCard)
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
