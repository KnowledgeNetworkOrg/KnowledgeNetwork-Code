using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

/// <summary>Writing one cost row for the step.</summary>
public sealed class StepCostRecording(
    IStepCosts costs,
    ILogger<StepCostRecording> logger,
    TimeProvider time)
{
    /// <summary>Never throws but for cancellation: a bookkeeping row must not change what a step did.</summary>
    internal void RecordCost(Run run, int position, RunStep step, StepRanWith ranWith, WatchedAgent watched)
    {
        var cost = CostOf(run, position, step, ranWith, watched);

        if (cost is null)
        {
            return;
        }

        try
        {
            costs.Record(cost);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex, "Run {RunId} could not record the cost of its step at position {Position}", run.Id, position);
        }
    }

    /// <summary>
    /// The row a step's cost would be, so a pair's single write can carry both (ADR-013 §5).
    /// </summary>
    internal StepCost CostOf(Run run, int position, RunStep step, StepRanWith ranWith, WatchedAgent watched) =>
        new()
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
            FinishedAt = time.GetUtcNow(),
            Duration = watched.Duration,
            Turns = watched.Turns,
            SizeInDollars = watched.SizeInDollars,
            Usage = watched.Usage,
        };
}
