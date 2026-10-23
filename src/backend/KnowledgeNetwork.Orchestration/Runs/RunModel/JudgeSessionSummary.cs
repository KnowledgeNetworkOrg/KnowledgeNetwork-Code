namespace KnowledgeNetwork.Orchestration.Runs.RunModel;

/// <summary>What the pull request needs of one judge session, without the store's whole row.</summary>
public sealed record JudgeSessionSummary
{
    public required int Number { get; init; }

    public required int StepId { get; init; }

    public int StepAttempt { get; init; }

    public int? Round { get; init; }

    public JudgeMoment Moment { get; init; }

    /// <summary>How the session ended; null while it is still running.</summary>
    public JudgeSessionOutcome? Outcome { get; init; }

    public IReadOnlyList<JudgeSituation> Situations { get; init; } = [];

    public IReadOnlyList<string> FilesLeft { get; init; } = [];

    public IReadOnlyList<string> FilesPutBack { get; init; } = [];
}

/// <summary>
/// The judge sessions of a run, as the pull request's words read them. Kept in the run model so
/// that area may read them without reaching up into the store.
/// </summary>
public interface IJudgeSessionList
{
    IReadOnlyList<JudgeSessionSummary> Of(string runId);
}
