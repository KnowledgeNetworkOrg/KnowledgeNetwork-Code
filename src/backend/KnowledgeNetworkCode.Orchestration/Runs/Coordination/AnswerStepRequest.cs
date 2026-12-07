using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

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

    /// <summary>
    /// Which of the three answers was given at a Decide step, or null when a person is answering an
    /// ordinary approve step with words alone.
    /// </summary>
    public DecideAnswer? Answer { get; init; }

    /// <summary>
    /// Each open held file's Allow or Drop at a decision that carries them. A file named twice, or
    /// one the decision does not carry, is refused.
    /// </summary>
    public IReadOnlyList<HeldFileAnswer>? HeldFiles { get; init; }

    /// <summary>
    /// Allow or Drop for an outside-written card the decision asks about, sent beside the choice.
    /// </summary>
    public DecideAnswer? CardAnswer { get; init; }
}
