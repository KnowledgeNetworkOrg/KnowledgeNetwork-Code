namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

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

    /// <summary>The model the session ran with, or null when none was recorded.</summary>
    public string? Model { get; init; }

    /// <summary>The effort the session ran with, or null when none was recorded.</summary>
    public string? Effort { get; init; }

    /// <summary>The paragraph the session pressed for the pull request, or null when it wrote none.</summary>
    public string? Summary { get; init; }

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
