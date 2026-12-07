using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Runs.StepMoves;

/// <summary>One step's move, in a write that moves more than one (ADR-013 §5).</summary>
public sealed record StepMoveWrite
{
    public required int Position { get; init; }

    public required StepEvent Event { get; init; }

    /// <summary>The step's sentence, for a move that ends it.</summary>
    public string? Detail { get; init; }

    /// <summary>The commit the working copy stood at, for a move to running.</summary>
    public string? StartCommit { get; init; }
}
