namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>What resuming a paused run amounted to.</summary>
/// <remarks>
/// A run that cannot be resumed — one that is not paused — is a refusal rather than a failure: the
/// resume did not apply, and the run is left exactly as it was.
/// </remarks>
public sealed record ResumeResult
{
    public required bool Succeeded { get; init; }

    /// <summary>One sentence a person can read without opening anything.</summary>
    public required string Detail { get; init; }
}
