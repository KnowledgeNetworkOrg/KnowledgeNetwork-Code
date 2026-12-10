using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record JudgeReport
{
    public required string Run { get; init; }

    public int? CardNumber { get; init; }

    public JudgePick? Judge { get; init; }

    public required int Count { get; init; }

    public required IReadOnlyList<JudgeReportSession> Sessions { get; init; }
}
