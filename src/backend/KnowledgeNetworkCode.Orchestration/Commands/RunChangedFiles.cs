using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed record RunChangedFiles
{
    public required string Run { get; init; }

    public int? CardNumber { get; init; }

    public required int Count { get; init; }

    public required IReadOnlyList<ChangedFile> Files { get; init; }
}
