namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record RunFindings
{
    public required string Run { get; init; }

    public int? CardNumber { get; init; }

    public required int Count { get; init; }

    public required IReadOnlyList<FindingRow> Findings { get; init; }
}
