namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record WaitingRuns
{
    public required int Count { get; init; }

    public required IReadOnlyList<WaitingRun> Runs { get; init; }
}
