using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record JudgeReportSession
{
    public required int Number { get; init; }

    public required JudgeMoment Moment { get; init; }

    public int? Round { get; init; }

    public required int Step { get; init; }

    public required int StepAttempt { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    public required string Agent { get; init; }

    public string? Model { get; init; }

    public string? Effort { get; init; }

    public JudgeSessionOutcome? Outcome { get; init; }

    public string? Summary { get; init; }

    public required IReadOnlyList<JudgeReportSituation> Situations { get; init; }

    public required IReadOnlyList<JudgeReportOpenQuestion> StillOpen { get; init; }

    public required IReadOnlyList<string> FilesLeft { get; init; }

    public required IReadOnlyList<string> FilesPutBack { get; init; }
}
