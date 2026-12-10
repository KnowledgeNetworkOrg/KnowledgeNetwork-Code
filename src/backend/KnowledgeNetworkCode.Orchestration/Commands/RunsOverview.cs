using KnowledgeNetworkCode.Orchestration.Runs.Coordination;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record RunsOverview
{
    public required IReadOnlyList<StateCount> Counts { get; init; }

    public required RunQueue Queue { get; init; }

    public required IReadOnlyList<RunOverviewRow> Runs { get; init; }
}
