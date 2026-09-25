namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>What a person sends to a run waiting at one of their steps.</summary>
/// <remarks>
/// The words are the step's words, exactly as an agent's closing message is its step's words: one
/// file, sealed by its commit, where a later step can be handed them
/// (<c>docs/ADR-007-step-words-live-in-files.md</c>), and every later agent step is handed them
/// (#153).
/// </remarks>
public sealed record AnswerStepRequest
{
    public string? Words { get; init; }
}
