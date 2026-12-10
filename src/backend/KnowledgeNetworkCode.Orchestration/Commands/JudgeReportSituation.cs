namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record JudgeReportSituation
{
    public required string Criterion { get; init; }

    public string? ProposedName { get; init; }

    public required string Seen { get; init; }

    public required string Evidence { get; init; }

    public required string WrittenBy { get; init; }

    public required bool Asked { get; init; }

    public string? Question { get; init; }
}
