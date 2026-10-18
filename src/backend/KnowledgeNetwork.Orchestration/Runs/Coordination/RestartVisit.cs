using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepMoves;
using KnowledgeNetwork.Orchestration.Runs.Storage;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>
/// The visit after a restart that <see cref="RunCoordinator.EndInterruptedRunsAsync"/> describes.
/// </summary>
public sealed class RestartVisit(
    IRunStore runs,
    StepMoveRecording stepMoves,
    IRunEventHub events,
    UnownedFolderSweep sweep)
{
    internal async Task VisitAsync(CancellationToken cancellationToken)
    {
        foreach (var run in runs.All())
        {
            if (RunQueueing.IsQueued(run))
            {
                continue;
            }

            if (run.CurrentPosition is { } position)
            {
                var step = run.Steps[position];

                if (step.State == RunStepState.Running
                    && step.Performer is RunPerformer.Tool or RunPerformer.Agent)
                {
                    stepMoves.Moving(run.Id, position, StepEvent.Interrupt, "The tool was stopped before this step finished.");
                }
                else if (step.State == RunStepState.Waiting
                    && step.Performer is RunPerformer.Tool or RunPerformer.Agent)
                {
                    stepMoves.Moving(run.Id, position, StepEvent.Interrupt, "The tool stopped before this step began.");
                }
                else if (step.State == RunStepState.Waiting
                    && step.Performer == RunPerformer.Person
                    && step.StartedAt is null)
                {
                    runs.Update(run.Id, current => current.Waiting(position));
                }
            }

            events.Close(run.Id);
        }

        await sweep.SweepUnownedAsync(cancellationToken);
    }
}
