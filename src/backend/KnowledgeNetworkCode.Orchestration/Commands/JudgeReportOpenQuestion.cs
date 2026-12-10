namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record JudgeReportOpenQuestion
{
    public required string Concern { get; init; }

    public required string Missing { get; init; }
}
