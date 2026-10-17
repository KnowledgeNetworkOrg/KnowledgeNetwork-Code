using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;

namespace KnowledgeNetwork.Orchestration.Runs.StepMoves;

/// <summary>What asking <see cref="IRunStore.Move"/> to move a step amounted to.</summary>
/// <remarks>
/// A refusal is an answer, not an exception: two moves that race are settled by the store, and the
/// one that lost is refused (ADR-009 §4). The caller decides how loudly to say so.
/// </remarks>
public abstract record MoveResult
{
    private MoveResult()
    {
    }

    /// <summary>The move was written, with the run as it is now stored.</summary>
    public sealed record Moved(Run Run) : MoveResult;

    /// <summary>
    /// The table does not allow this move from the step's state, or the run has no step at that
    /// position; nothing was written.
    /// </summary>
    /// <param name="Run">The run as stored, which the move was refused against.</param>
    /// <param name="State">The step's state as it stands, or null when there is no such step.</param>
    /// <param name="Detail">One sentence saying why.</param>
    public sealed record Refused(Run Run, RunStepState? State, string Detail) : MoveResult;

    /// <summary>There is no such run: it was discarded while it worked.</summary>
    public sealed record NoSuchRun : MoveResult;
}
