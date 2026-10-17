namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>What discarding a run amounted to.</summary>
/// <remarks>
/// A run that cannot be discarded yet — it is still working, or its pass is still coming to rest —
/// is a refusal rather than a failure: the discard did not apply, and the run is left exactly as
/// it was.
/// </remarks>
public sealed record DiscardResult
{
    public required bool Succeeded { get; init; }

    /// <summary>One sentence a person can read without opening anything.</summary>
    public required string Detail { get; init; }
}
