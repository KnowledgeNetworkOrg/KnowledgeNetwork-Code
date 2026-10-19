using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs.StepRunning;

/// <summary>Writing one cost row for the step.</summary>
public sealed class StepCostRecording(
    IStepCosts? costs,
    ILogger<StepCostRecording> logger,
    TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Never throws but for cancellation: a bookkeeping row must not change what a step did.</summary>
    internal void RecordCost(Run run, int position, RunStep step, StepRanWith ranWith, WatchedAgent watched)
    {
        try
        {
            costs!.Record(new StepCost
            {
                RunId = run.Id,
                PositionWhenWritten = position,
                StepId = step.Id,
                Attempt = step.Attempt,
                Kind = step.Kind,
                Name = step.Name,
                Origin = step.Origin,
                Round = step.Round,
                Agent = step.Agent ?? run.Agent,
                Program = ranWith.Program,
                Model = ranWith.Model,
                Effort = ranWith.Effort,
                Outcome = watched.Outcome,
                FinishedAt = _time.GetUtcNow(),
                Duration = watched.Duration,
                Turns = watched.Turns,
                SizeInDollars = watched.SizeInDollars,
                Usage = watched.Usage,
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex, "Run {RunId} could not record the cost of its step at position {Position}", run.Id, position);
        }
    }
}
