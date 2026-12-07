using System.Diagnostics;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>Moves a run's steps through the store, logging a move that was refused.</summary>
public sealed class StepMoveRecording(
    IRunStore runs,
    IRunEventHub events,
    ILogger<StepMoveRecording> logger)
{
    /// <summary>
    /// Moves a step through the store, and says so when the move is refused rather than throwing.
    /// </summary>
    /// <remarks>
    /// A refused move on a run that has already ended lost a race to a cancel, a failure or an
    /// interrupt, and is logged quietly. Any other refusal is a bug somewhere: it is logged as an
    /// error, and the run's transcript is closed. A run discarded while it worked is no error at all.
    /// </remarks>
    /// <returns>The run as stored after the move, or null when it was refused or the run is gone.</returns>
    internal Run? Moving(
        string runId,
        int position,
        StepEvent @event,
        string? detail = null,
        string? startCommit = null,
        Func<Run, Run>? otherChanges = null)
    {
        switch (runs.Move(runId, position, @event, detail, startCommit, otherChanges))
        {
            case MoveResult.Moved moved:
                return moved.Run;

            case MoveResult.Refused refused when refused.Run.State.IsEnded():
                logger.LogInformation(
                    "Run {RunId} had already ended, so step {Position} was not moved by {Event}: {Detail}",
                    runId, position, @event, refused.Detail);

                return null;

            case MoveResult.Refused refused:
                logger.LogError(
                    "Run {RunId} could not move step {Position} by {Event}, because it is {State}: {Detail}",
                    runId, position, @event, refused.State, refused.Detail);

                // Nothing in this process will move the run again, so a watching tab is told so
                // rather than left waiting for an end that never arrives.
                events.Close(runId);

                return null;

            case MoveResult.NoSuchRun:
                return null;

            default:
                throw new UnreachableException();
        }
    }

    /// <summary>
    /// Moves several steps in one write, saying so when one of them is refused rather than throwing.
    /// </summary>
    /// <returns>The run as stored after every move, or null when one was refused or the run is gone.</returns>
    internal Run? MovingAll(
        string runId,
        IReadOnlyList<StepMoveWrite> moves,
        Func<Run, Run>? otherChanges = null,
        IReadOnlyList<StepCost>? costs = null)
    {
        switch (runs.MoveAll(runId, moves, otherChanges, costs))
        {
            case MoveResult.Moved moved:
                return moved.Run;

            case MoveResult.Refused refused when refused.Run.State.IsEnded():
                logger.LogInformation(
                    "Run {RunId} had already ended, so {Count} steps were not moved: {Detail}",
                    runId, moves.Count, refused.Detail);

                return null;

            case MoveResult.Refused refused:
                logger.LogError(
                    "Run {RunId} could not move {Count} steps, because it is {State}: {Detail}",
                    runId, moves.Count, refused.State, refused.Detail);

                events.Close(runId);

                return null;

            case MoveResult.NoSuchRun:
                return null;

            default:
                throw new UnreachableException();
        }
    }
}
