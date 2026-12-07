namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// What undoing a discarded run's published work amounted to; when it is not dealt with is said on
/// <see cref="PublishedWorkUndo.UndoPublishedAsync"/>.
/// </summary>
internal sealed record UndoResult
{
    /// <summary>Whether the run's pull request is no longer open on GitHub.</summary>
    public required bool DealtWith { get; init; }

    /// <summary>
    /// What became of the run's pull request, or null when the undo ran no further than its answer.
    /// </summary>
    public UndoPullRequest? PullRequest { get; init; }
}
