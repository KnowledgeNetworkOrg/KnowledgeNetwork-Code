using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record RunStandstill
{
    public required string Run { get; init; }

    public int? CardNumber { get; init; }

    public required string CardTitle { get; init; }

    public required RunState State { get; init; }

    public int? PullRequestNumber { get; init; }

    public string? PullRequestUrl { get; init; }

    public required StandstillKind Standstill { get; init; }

    public StandstillStep? Step { get; init; }

    public PauseFacts? Pause { get; init; }

    public RunQueue? Queue { get; init; }

    public int? PlaceInLine { get; init; }
}
