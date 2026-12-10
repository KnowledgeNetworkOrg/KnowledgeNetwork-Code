using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record RunOverviewRow
{
    public required string Run { get; init; }

    public required string Repository { get; init; }

    public int? CardNumber { get; init; }

    public required string CardTitle { get; init; }

    public required RunState State { get; init; }

    public required StandstillKind Standstill { get; init; }

    public required bool WaitsOnThePerson { get; init; }

    public string? Step { get; init; }

    public int? StepNumber { get; init; }

    public int? StepCount { get; init; }

    public int? PullRequestNumber { get; init; }

    public string? PullRequestUrl { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }
}
