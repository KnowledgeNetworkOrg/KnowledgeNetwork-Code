using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record StateCount
{
    public required RunState State { get; init; }

    public required int Count { get; init; }
}
