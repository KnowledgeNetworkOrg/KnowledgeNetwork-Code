namespace KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

/// <summary>One commit from a side of a merge, as the history block names it.</summary>
public sealed record HistoryCommit(string Id, string Subject, IReadOnlyList<string> Paths);

/// <summary>
/// One side of a merge: how much it has since the two last agreed, how much of that touched the
/// files the merge conflicted in, and the newest of those.
/// </summary>
public sealed record MergeSideHistory(int Commits, int Touching, IReadOnlyList<HistoryCommit> Newest);

/// <summary>The two sides of a merge, in parent order: the branch merged into first, the branch merged in second.</summary>
public sealed record MergeHistory(MergeSideHistory First, MergeSideHistory Second)
{
    public static readonly MergeHistory Nothing = new(
        new MergeSideHistory(0, 0, []),
        new MergeSideHistory(0, 0, []));
}
