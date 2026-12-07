namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>What became of a discarded run's pull request while its published work was undone.</summary>
internal enum UndoPullRequest
{
    /// <summary>The run never opened one.</summary>
    None,

    /// <summary>This undo closed it, or it was already closed.</summary>
    Closed,

    /// <summary>It was merged before the discard, so none of what it published was touched.</summary>
    Merged,

    /// <summary>GitHub says it is no longer there.</summary>
    Gone,
}
