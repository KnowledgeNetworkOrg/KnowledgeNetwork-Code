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
    /// Review the workflow wrote the nearest earlier Review.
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
        // never an older gate's beside it or in its place. An older decision in the review loop is
        // still in the thread, labelled as what was said then.
        var (gate, answer) = await LatestPersonWordAsync(run, position, directory, cancellationToken);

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

        if (step.Kind != RunStepKind.Plan && handed is { } previousStep)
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

        // The loop's earlier rounds. The step handed over as the previous step's words, and the
        // gate's answer, already travel under headings of their own, and carrying the same text
        // twice would pay for it twice and describe it two contradictory ways.
        var thread = await ThreadAsync(
            run,
            position,
            handed?.Position,
            answer.Length > 0 ? gate?.Position : null,
            directory,
            cancellationToken);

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
                    Level: ReviewLevels.Of(run))),
                previous.Length == 0);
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
                Findings: reviewFindings)),
            false);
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
    /// <param name="handed">The step whose words this step is handed as the previous step's; left out.</param>
    /// <param name="gate">The gate whose answer this step is handed; its words are not repeated.</param>
    private async Task<IReadOnlyList<AgentPrompts.ThreadEntry>> ThreadAsync(
        Run run,
        int position,
        int? handed,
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

        var entries = earlier.Where(entry => entry.Position != handed).ToList();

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
    /// every test Fix included. A test Fix still answers its Check.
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
                && !(reviewsTheChange && earlier is { Kind: RunStepKind.Check, BlockPart: not null }));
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
    /// </remarks>
    private async Task<((int Position, RunStep Step)? Gate, string Words)> LatestPersonWordAsync(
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

            return ((at, earlier), words);
        }

        return (null, "");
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
