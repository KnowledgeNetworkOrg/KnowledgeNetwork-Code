namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>What cancelling a run amounted to.</summary>
/// <remarks>
/// A run that cannot be cancelled — it has ended, or it has started publishing — is a refusal
/// rather than a failure: the cancel did not apply, and the run is left exactly as it was.
/// </remarks>
public sealed record CancelResult
{
    public required bool Succeeded { get; init; }

    /// <summary>One sentence a person can read without opening anything.</summary>
    public required string Detail { get; init; }
}
