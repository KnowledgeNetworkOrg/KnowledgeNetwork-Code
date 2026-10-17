namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>What merging a run's pull request amounted to.</summary>
/// <remarks>
/// A run with no pull request is a refusal rather than a failure: there is nothing to merge, and the
/// request did not apply. A GitHub that refuses to merge is neither — it is an upstream failure,
/// and it arrives as <c>GitHubCliException</c> before this is ever built.
/// </remarks>
public sealed record MergeResult
{
    public required bool Succeeded { get; init; }

    /// <summary>One sentence a person can read without opening anything.</summary>
    public required string Detail { get; init; }
}
