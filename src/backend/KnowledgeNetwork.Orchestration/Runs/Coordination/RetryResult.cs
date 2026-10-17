namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>What retrying an ended run amounted to.</summary>
/// <remarks>
/// A run that cannot be retried — one that has not ended, a finished one, one whose working copy is
/// gone — is a refusal rather than a failure: the retry did not apply, and the run is left exactly
/// as it was.
/// </remarks>
public sealed record RetryResult
{
    public required bool Succeeded { get; init; }

    /// <summary>One sentence a person can read without opening anything.</summary>
    public required string Detail { get; init; }
}
