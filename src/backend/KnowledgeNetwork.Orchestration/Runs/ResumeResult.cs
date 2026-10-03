namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>What resuming an ended run amounted to.</summary>
/// <remarks>
/// A run that cannot be resumed — one that has not ended, a finished one, one whose working copy is
/// gone — is a refusal rather than a failure: the resume did not apply, and the run is left exactly
/// as it was. A run that resumed answers with a sentence about the attempt that has begun.
/// </remarks>
public sealed record ResumeResult
{
    public required bool Succeeded { get; init; }

    /// <summary>One sentence a person can read without opening anything.</summary>
    public required string Detail { get; init; }
}
