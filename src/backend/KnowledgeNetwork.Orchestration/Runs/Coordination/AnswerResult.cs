namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>What answering a waiting run amounted to.</summary>
/// <remarks>
/// A run that is not waiting at a person's step is a refusal rather than a failure: the answer did
/// not apply, and the run is left exactly as it was. A file or a commit that could not be written
/// is also a refusal, because the answer is only taken when its file is sealed by its commit.
/// </remarks>
public sealed record AnswerResult
{
    public required bool Succeeded { get; init; }

    /// <summary>One sentence a person can read without opening anything.</summary>
    public required string Detail { get; init; }
}
