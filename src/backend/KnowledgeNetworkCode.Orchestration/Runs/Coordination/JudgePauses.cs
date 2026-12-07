using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>A pause the judge's questions were written onto, at its zero-based position.</summary>
public sealed record JudgePause(int Position);

/// <summary>A locked file still unanswered, as a pause asks the person about it.</summary>
public sealed record HeldFileFact(string File, bool EarlierAllowNoLongerApplies);

/// <summary>
/// Gathers every question a judge session asked, and every locked file still unanswered, into the
/// one pause a run stops at, joining a loop's own decision where there is one (ADR-014 §5).
/// </summary>
/// <remarks>
/// A pause this writes is where the run stands, not a step it has yet to walk to, so it carries
/// the moment it began waiting (<see cref="RunEdits.Waiting"/>): a person can answer it, and a wait
/// for its decision sees it, whether the walk reached it or it was created under the walk (#738).
/// </remarks>
public sealed class JudgePauses(IRunStore runs, IJudgeSessions sessions, TimeProvider time)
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
    /// Writes the questions and held files onto the round's own decision, or onto a new decision
    /// directly before what follows it. Null when there is nothing to ask. Called only from
    /// <c>RoundEnding.EndAsync</c>, the one end of a round; a new end of a round goes through it.
    /// </summary>
    public JudgePause? AfterRound(
        string runId,
        Run ended,
        int followedPosition,
        LoopDecision decision,
        IReadOnlyList<JudgeQuestion> asked,
        IReadOnlyList<HeldFileFact>? held = null)
    {
        var questions = Gather(runId, ended, asked);
        var files = held ?? [];

        if (questions.Count == 0 && files.Count == 0)
        {
            return null;
        }

        if (RoundDecision(ended, decision) is { } existing)
        {
            var concerns = Joined(existing.Step, questions, files);

            runs.Update(runId, current => current.WithStep(
                PositionOf(current, existing.Step.Id),
                step => step with { Concerns = concerns }));

            return new JudgePause(existing.Position);
        }

        var insertAfter = InsertAfter(ended, followedPosition, decision);

        return Insert(
            runId,
            ended,
            insertAfter,
            ended.Steps[insertAfter].Stage,
            questions,
            files);
    }

    /// <summary>Writes the questions and held files onto a new decision directly before Land.</summary>
    public JudgePause? BeforeLand(
        string runId,
        Run run,
        IReadOnlyList<JudgeQuestion> asked,
        IReadOnlyList<HeldFileFact>? held = null)
    {
        var questions = Gather(runId, run, asked);
        var files = held ?? [];

        return questions.Count == 0 && files.Count == 0
            ? null
            : Insert(runId, run, run.Steps.Count - 2, RunStage.Delivery, questions, files);
    }

    /// <summary>
    /// Writes a new decision directly before <paramref name="position"/>, asking whether a card
    /// written outside the repository may be run as it reads now.
    /// </summary>
    /// <remarks>
    /// A concern asked again keeps the id its first asking gave it, so a re-ask names the first pause.
    /// </remarks>
    public JudgePause? BeforeStep(
        string runId,
        Run run,
        int position,
        string sentence,
        string cardVersion,
        string cardText)
    {
        if (position <= 0 || position >= run.Steps.Count)
        {
            return null;
        }

        var first = run.Steps
            .SelectMany(step => step.Concerns ?? [])
            .FirstOrDefault(concern => concern.Kind == PauseConcernKind.OutsideCard)?.Id;

        return Insert(
            runId,
            run,
            position - 1,
            run.Steps[position - 1].Stage,
            [],
            [],
            origin: RunStepOrigin.OutsideCard,
            detail: sentence,
            concern: id => new PauseConcern
            {
                Id = first ?? $"{id}.1",
                Kind = PauseConcernKind.OutsideCard,
                Sentence = sentence,
                CardVersion = cardVersion,
                CardText = cardText,
            });
    }

    /// <summary>
    /// Asks again the questions a person's answer left open, in one pause directly after the
    /// answered one: the held-file pause that same answer added, when it did, otherwise a new
    /// decision. Null when no open question names a question of the answered pause.
    /// </summary>
    public JudgePause? AfterAnswer(
        string runId,
        int answered,
        IReadOnlyList<OpenQuestion> open,
        bool heldPauseAdded)
    {
        var written = false;

        runs.Update(runId, current =>
        {
            var missing = open.ToDictionary(question => question.Concern, question => question.Missing, StringComparer.Ordinal);
            var asked = LoopRules.QuestionsOf(current.Steps[answered])
                .Where(concern => missing.ContainsKey(concern.Id))
                .Select(concern => concern with { Answer = null, Missing = missing[concern.Id] })
                .ToList();

            if (asked.Count == 0)
            {
                return current;
            }

            written = true;

            return heldPauseAdded && current.Steps[answered + 1].Origin == RunStepOrigin.LockedFiles
                ? current
                    .Waiting(answered + 1, time.GetUtcNow())
                    .WithStep(answered + 1, held => held with
                    {
                        Detail = $"This run still needs your Allow or Drop for {FileListText.FilesNamed(HeldOf(held))}, "
                            + "and the conflict judge read your answer and found it left some questions open.",
                        Concerns = [.. asked, .. held.Concerns ?? []],
                    })
                : current.Applying(new LoopChange
                {
                    InsertAfterPosition = answered,
                    StepCountWhenDecided = current.Steps.Count,
                    KindAtInsertPosition = current.Steps[answered].Kind,
                    Stage = current.Steps[answered].Stage,
                    Added =
                    [
                        new RunStep
                        {
                            Name = LoopRules.DecisionName,
                            Kind = RunStepKind.Approve,
                            Performer = RunPerformer.Person,
                            Origin = RunStepOrigin.ConflictJudge,
                            Detail = "The conflict judge read your answer and found it left some questions open.",
                            Stage = current.Steps[answered].Stage,
                            Concerns = asked,
                        },
                    ],
                    AddsADecision = true,
                }).Waiting(answered + 1, time.GetUtcNow());
        });

        return written ? new JudgePause(answered + 1) : null;
    }

    private JudgePause Insert(
        string runId,
        Run run,
        int insertAfter,
        RunStage stage,
        IReadOnlyList<JudgeQuestion> questions,
        IReadOnlyList<HeldFileFact> held,
        RunStepOrigin? origin = null,
        string? detail = null,
        Func<int, PauseConcern>? concern = null)
    {
        var stepOrigin = origin
            ?? (questions.Count > 0 ? RunStepOrigin.ConflictJudge : RunStepOrigin.LockedFiles);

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
                    Origin = stepOrigin,
                    Detail = detail ?? (questions.Count > 0 ? DecisionSentence : HeldSentence(held)),
                    Stage = stage,
                    BlockPart = stepOrigin == RunStepOrigin.ConflictJudge ? PartHeldBack(run, insertAfter) : null,
                },
            ],
            AddsADecision = true,
        };

        var position = insertAfter + 1;

        runs.Update(runId, current =>
        {
            var applied = current.Applying(change);
            var id = applied.Steps[position].Id;

            return applied
                .Waiting(position, time.GetUtcNow())
                .WithStep(position, step => step with
                {
                    Concerns = concern is null ? Built(id, questions, held) : [concern(id)],
                });
        });

        return new JudgePause(position);
    }

    private static string HeldSentence(IReadOnlyList<HeldFileFact> held) =>
        $"This run changed locked files: {FileListText.FilesNamed([.. held.Select(file => file.File)])}. "
        + "Allow keeps a file's change; Drop puts back the version you last allowed, on the base as the run last merged it.";

    private static IReadOnlyList<string> HeldOf(RunStep step) =>
        [.. (step.Concerns ?? [])
            .Where(concern => concern.Kind == PauseConcernKind.LockedFiles && concern.File is { Length: > 0 })
            .Select(concern => concern.File!)];

    /// <summary>
    /// The part of the review block the step directly after the new decision belongs to, when the
    /// review loop added that step; null before a step the workflow placed, whose Continue without
    /// resolution ends nothing (ADR-014 §5).
    /// </summary>
    internal static RunStepBlockPart? PartHeldBack(Run run, int insertAfter) =>
        insertAfter + 1 < run.Steps.Count && run.Steps[insertAfter + 1].Origin == RunStepOrigin.ReviewLoop
            ? run.Steps[insertAfter + 1].BlockPart
            : null;

    /// <summary>
    /// The round's own decision among the steps it added, if any. A locked-files decision is never
    /// joined, and a loop's own decision after it is.
    /// </summary>
    internal static (int Position, RunStep Step)? RoundDecision(Run ended, LoopDecision decision)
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
    internal static int InsertAfter(Run ended, int followedPosition, LoopDecision decision)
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

    private static IReadOnlyList<PauseConcern> Built(
        int decision,
        IReadOnlyList<JudgeQuestion> questions,
        IReadOnlyList<HeldFileFact> held)
    {
        var concerns = new List<PauseConcern>();

        foreach (var question in questions)
        {
            concerns.Add(ConcernOf(decision, concerns.Count + 1, question));
        }

        foreach (var file in held)
        {
            concerns.Add(HeldConcernOf(decision, concerns.Count + 1, file));
        }

        return concerns;
    }

    internal static IReadOnlyList<PauseConcern> Joined(
        RunStep step,
        IReadOnlyList<JudgeQuestion> questions,
        IReadOnlyList<HeldFileFact> held)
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
        var files = concerns
            .Where(concern => concern.Kind == PauseConcernKind.LockedFiles && concern.File is not null)
            .Select(concern => concern.File!)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var question in questions)
        {
            if (carried.Add((question.Session, question.Place)))
            {
                concerns.Add(ConcernOf(step.Id, concerns.Count + 1, question));
            }
        }

        foreach (var file in held)
        {
            if (files.Add(file.File))
            {
                concerns.Add(HeldConcernOf(step.Id, concerns.Count + 1, file));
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

    private static PauseConcern HeldConcernOf(int decision, int number, HeldFileFact file) => new()
    {
        Id = $"{decision}.{number}",
        Kind = PauseConcernKind.LockedFiles,
        Sentence = $"`{file.File}` differs from the version you last allowed.",
        File = file.File,
        EarlierAllowNoLongerApplies = file.EarlierAllowNoLongerApplies,
    };

    internal static HashSet<(int Session, int Place)> Carried(Run run) =>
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
