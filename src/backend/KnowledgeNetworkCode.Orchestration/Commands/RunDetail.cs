using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record RunDetail
{
    public required string Id { get; init; }

    public required string Repository { get; init; }

    public int? CardNumber { get; init; }

    public required string CardTitle { get; init; }

    public string? Branch { get; init; }

    public string? BaseBranch { get; init; }

    public required string Agent { get; init; }

    public required string Level { get; init; }

    public required RunState State { get; init; }

    public required StandstillKind Standstill { get; init; }

    public int? PullRequestNumber { get; init; }

    public string? PullRequestUrl { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    public required IReadOnlyList<StepRow> Steps { get; init; }
}
