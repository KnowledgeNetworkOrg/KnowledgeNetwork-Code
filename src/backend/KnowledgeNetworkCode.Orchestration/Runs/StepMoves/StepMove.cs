using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Runs.StepMoves;

/// <summary>One move of one step, as a row of the <c>StepMoves</c> table holds it.</summary>
/// <remarks>
/// The columns are <c>docs/RUN_STORE_DESIGN.md</c> §11's. Moves are only ever appended, and go with
/// their run on Discard.
/// </remarks>
public sealed record StepMove
{
    public required string RunId { get; init; }

    /// <summary>The move's number within its run, from 1: the order the moves happened in.</summary>
    public required int Number { get; init; }

    /// <summary>The step's position in the run's list when this move was made: a fact about that moment.</summary>
    public required int PositionWhenWritten { get; init; }

    /// <summary>The step this move is filed under: its <see cref="RunStep.Id"/>.</summary>
    public required int StepId { get; init; }

    public required RunStepState FromState { get; init; }

    public required StepEvent Event { get; init; }

    public required RunStepState ToState { get; init; }

    public required DateTimeOffset MovedAt { get; init; }

    /// <summary>
    /// On a move to <see cref="RunStepState.Running"/>, the step's starting point; on any other
    /// move, the commit the step's attempt ended on, when it made one. Null otherwise.
    /// </summary>
    public string? BranchCommit { get; init; }
}
