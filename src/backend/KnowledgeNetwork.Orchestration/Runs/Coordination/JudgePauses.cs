using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>A pause the judge's questions were written onto, at its zero-based position.</summary>
public sealed record JudgePause(int Position);

/// <summary>
/// Gathers every question a judge session asked into the one pause a run stops at, joining a loop's
/// own decision where there is one (ADR-014 §5).
/// </summary>
public sealed class JudgePauses(IRunStore runs, IJudgeSessions sessions)
{
    /// <summary>The sentence a new judge's decision carries; its questions are its concerns.</summary>
    private const string DecisionSentence = "The conflict judge has something to ask the person.";

    /// <summary>
    /// This session's questions and every earlier one no concern has carried yet, each once. A tool
    /// stopped between a session and its pause therefore loses no question at the next moment.
    /// </summary>
    public IReadOnlyList<JudgeQuestion> Gather(
        string runId,
        Run run,
        IReadOnlyList<JudgeQuestion> current)
    {
        var questions = new List<JudgeQuestion>();
        var seen = new HashSet<(int Session, int Place)>();
        var carried = Carried(run);

        foreach (var question in current)
        {
            if (!carried.Contains((question.Session, question.Place))
                && seen.Add((question.Session, question.Place)))
            {
                questions.Add(question);
            }
        }

        foreach (var session in sessions.Of(runId))
        {
            if (session.Outcome != JudgeSessionOutcome.Done)
            {
                continue;
            }

            foreach (var question in JudgeQuestions.AskedIn(session.Number, session.Situations))
            {
                if (!carried.Contains((question.Session, question.Place))
                    && seen.Add((question.Session, question.Place)))
                {
                    questions.Add(question);
                }
            }
        }

        return questions;
    }

    /// <summary>
    /// Writes the questions onto the round's own decision, or onto a new judge's decision directly
    /// before what follows it. Null when there is no question to write.
    /// </summary>
    public JudgePause? AfterRound(
        string runId,
        Run ended,
        int followedPosition,
        LoopDecision decision,
        IReadOnlyList<JudgeQuestion> asked)
    {
        var questions = Gather(runId, ended, asked);

        if (questions.Count == 0)
        {
            return null;
        }

        if (RoundDecision(ended, decision) is { } existing)
        {
            var concerns = Joined(existing.Step, questions);

            runs.Update(runId, current => current.WithStep(
                PositionOf(current, existing.Step.Id),
                step => step with { Concerns = concerns }));

            return new JudgePause(existing.Position);
        }

        var insertAfter = InsertAfter(ended, followedPosition, decision);

        return Insert(runId, ended, insertAfter, ended.Steps[insertAfter].Stage, questions);
    }

    /// <summary>Writes the questions onto a new judge's decision directly before Land.</summary>
    public JudgePause? BeforeLand(
        string runId,
        Run run,
        IReadOnlyList<JudgeQuestion> asked)
    {
        var questions = Gather(runId, run, asked);

        return questions.Count == 0
            ? null
            : Insert(runId, run, run.Steps.Count - 2, RunStage.Delivery, questions);
    }

    private JudgePause Insert(
        string runId,
        Run run,
        int insertAfter,
        RunStage stage,
        IReadOnlyList<JudgeQuestion> questions)
    {
        var change = new LoopChange
        {
            InsertAfterPosition = insertAfter,
            StepCountWhenDecided = run.Steps.Count,
            KindAtInsertPosition = run.Steps[insertAfter].Kind,
            Stage = stage,
            Added =
            [
                new RunStep
                {
                    Name = LoopRules.DecisionName,
                    Kind = RunStepKind.Approve,
                    Performer = RunPerformer.Person,
                    Origin = RunStepOrigin.ConflictJudge,
                    Detail = DecisionSentence,
                    Stage = stage,
                    BlockPart = PartHeldBack(run, insertAfter),
                },
            ],
            AddsADecision = true,
        };

        var position = insertAfter + 1;

        runs.Update(runId, current =>
        {
            var applied = current.Applying(change);
            var id = applied.Steps[position].Id;

            return applied.WithStep(position, step => step with { Concerns = Built(id, questions) });
        });

        return new JudgePause(position);
    }

    /// <summary>
    /// The part of the review block the step directly after the new decision belongs to, when the
    /// review loop added that step; null before a step the workflow placed, whose Continue without
    /// resolution ends nothing (ADR-014 §5).
    /// </summary>
    private static RunStepBlockPart? PartHeldBack(Run run, int insertAfter) =>
        insertAfter + 1 < run.Steps.Count && run.Steps[insertAfter + 1].Origin == RunStepOrigin.ReviewLoop
            ? run.Steps[insertAfter + 1].BlockPart
            : null;

    /// <summary>
    /// The round's own decision among the steps it added, if any. A locked-files decision is never
    /// joined, and a loop's own decision after it is.
    /// </summary>
    private static (int Position, RunStep Step)? RoundDecision(Run ended, LoopDecision decision)
    {
        if (decision.Change is not { } change)
        {
            return null;
        }

        var start = change.InsertAfterPosition + 1;
        var end = Math.Min(start + change.Added.Count, ended.Steps.Count);

        for (var position = start; position < end; position++)
        {
            var step = ended.Steps[position];

            if (LoopRules.IsDecision(step) && step.Origin != RunStepOrigin.LockedFiles)
            {
                return (position, step);
            }
        }

        return null;
    }

    /// <summary>
    /// Where a new judge's decision goes: directly after the round's step, or after a locked-files
    /// decision the round put first, and so directly before what follows.
    /// </summary>
    private static int InsertAfter(Run ended, int followedPosition, LoopDecision decision)
    {
        var start = followedPosition + 1;
        var end = Math.Min(start + (decision.Change?.Added.Count ?? 0), ended.Steps.Count);
        var at = followedPosition;

        for (var position = start; position < end; position++)
        {
            if (ended.Steps[position].Origin == RunStepOrigin.LockedFiles)
            {
                at = position;
            }
        }

        return at;
    }

    private static IReadOnlyList<PauseConcern> Built(int decision, IReadOnlyList<JudgeQuestion> questions)
    {
        var concerns = new List<PauseConcern>();

        foreach (var question in questions)
        {
            concerns.Add(ConcernOf(decision, concerns.Count + 1, question));
        }

        return concerns;
    }

    private static IReadOnlyList<PauseConcern> Joined(RunStep step, IReadOnlyList<JudgeQuestion> questions)
    {
        var concerns = step.Concerns is { Count: > 0 } stored
            ? stored.ToList()
            : [
                new PauseConcern
                {
                    Id = $"{step.Id}.1",
                    Kind = LoopRules.ConcernKindOf(step),
                    Sentence = step.Detail ?? "",
                },
            ];
        var carried = concerns
            .Where(concern => concern.Kind == PauseConcernKind.JudgeQuestion)
            .Select(concern => (concern.Session, concern.Place))
            .ToHashSet();

        foreach (var question in questions)
        {
            if (carried.Add((question.Session, question.Place)))
            {
                concerns.Add(ConcernOf(step.Id, concerns.Count + 1, question));
            }
        }

        return concerns;
    }

    private static PauseConcern ConcernOf(int decision, int number, JudgeQuestion question) => new()
    {
        Id = $"{decision}.{number}",
        Kind = PauseConcernKind.JudgeQuestion,
        Sentence = question.Question,
        Seen = question.Seen,
        Reason = question.Reason,
        Session = question.Session,
        Place = question.Place,
    };

    private static HashSet<(int Session, int Place)> Carried(Run run) =>
        [.. run.Steps
            .SelectMany(step => step.Concerns ?? [])
            .Where(concern => concern is { Kind: PauseConcernKind.JudgeQuestion, Session: not null, Place: not null })
            .Select(concern => (concern.Session!.Value, concern.Place!.Value))];

    private static int PositionOf(Run run, int stepId)
    {
        for (var position = 0; position < run.Steps.Count; position++)
        {
            if (run.Steps[position].Id == stepId)
            {
                return position;
            }
        }

        throw new InvalidOperationException($"The run has no step with id {stepId}.");
    }
}
