using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// The visit after a restart that <see cref="RunCoordinator.EndInterruptedRunsAsync"/> describes.
/// </summary>
public sealed class RestartVisit(
    IRunStore runs,
    StepMoveRecording stepMoves,
    IRunEventHub events,
    UnownedFolderSweep sweep,
    IOptionsMonitor<RunOptions> runOptions,
    TimeProvider time,
    JudgeAsking judge,
    IJudgeSessions judgeSessions,
    ILogger<RestartVisit> logger)
{
    internal async Task VisitAsync(CancellationToken cancellationToken)
    {
        // A session the tool stopped is dropped, never run again, and its working folder goes.
        judgeSessions.DropUnfinished();
        judge.RemoveLeftoverFolders();

        foreach (var run in runs.All())
        {
            if (RunQueueing.IsQueued(run))
            {
                continue;
            }

            if (run.CurrentPosition is { } position)
            {
                var pair = ReviewPair.Containing(run, position);

                if (pair is { } round)
                {
                    var running = new[] { round.First, round.Second }
                        .Where(at => run.Steps[at].State == RunStepState.Running)
                        .ToList();

                    if (running.Count > 0)
                    {
                        stepMoves.MovingAll(
                            run.Id,
                            running
                                .Select(at => new StepMoveWrite
                                {
                                    Position = at,
                                    Event = StepEvent.Interrupt,
                                    Detail = "The tool was stopped before this step finished.",
                                })
                                .ToList());

                        events.Close(run.Id);

                        continue;
                    }
                }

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
                    runs.Update(run.Id, current => current.Waiting(position, time.GetUtcNow()));
                }
            }

            events.Close(run.Id);
        }

        // The sweep is given back the moment it runs out of time, because a slow folder must not
        // hold the tool's start open. It swallows its own errors, this cancel included, so the
        // limit is only seen here, once it has returned.
        var limit = runOptions.CurrentValue.StartupSweepLimit;

        using var timed = new CancellationTokenSource(TimeSpan.FromMinutes(limit), time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timed.Token);

        await sweep.SweepUnownedAsync(linked.Token);

        if (timed.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                "The clean-up of unowned working copies was stopped after {Minutes}; "
                + "the rest are cleaned up at the next start.",
                RunOptions.AsMinutes(limit));
        }
    }
}
