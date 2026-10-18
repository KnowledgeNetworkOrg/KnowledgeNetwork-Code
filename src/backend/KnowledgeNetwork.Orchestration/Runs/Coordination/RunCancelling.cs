using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepMoves;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>
/// Cancels a run: ends its agent, lets what it left come to rest, and records the cancel.
/// </summary>
public sealed class RunCancelling(
    IRunStore runs,
    IAgentStepRunner steps,
    StepMoveRecording stepMoves,
    DraftPullRequestUpkeep draftPullRequests,
    IRunEventHub events,
    LiveAttempts live,
    ILogger<RunCancelling> logger)
{
    /// <summary>The cancel itself, with the run's one-writer slot already held by the caller.</summary>
    /// <remarks>
    /// The order is the point: the agent is ended first and its work left to come to rest, then
    /// what it left is committed, then the row records the cancel, and only then is the transcript
    /// closed — so nothing can publish into a transcript after it has been closed. The working
    /// copy is never released.
    /// </remarks>
    internal async Task<CancelResult?> CancelHeldAsync(string id, CancellationToken stopping)
    {
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        if (Uncancellable(run) is { } early)
        {
            return RunCoordinator.CancelRefused(early);
        }

        var attempt = live.AttemptFor(id, stopping);
        string? refusal;

        // Asked again under the lock landing starts under, so a cancel either comes before landing
        // and landing never starts, or comes after and is refused. Never half of each.
        lock (attempt)
        {
            var current = attempt.Settled ? null : runs.Find(id);

            refusal = Uncancellable(current);

            if (refusal is null)
            {
                attempt.Cancelling = true;
            }
            else if (!attempt.Settled && attempt.Work.IsCompleted && (current is null || current.State.IsEnded()))
            {
                // An attempt made just now for a run that ended in the meantime: no work of its own
                // will ever finish to settle it.
                live.Settle(id, attempt);
            }
        }

        if (refusal is not null)
        {
            return RunCoordinator.CancelRefused(refusal);
        }

        try
        {
            // Reaches the agent, not only the record: cancelling a streaming process kills its
            // whole process tree.
            await attempt.Source.CancelAsync();

            // Never faults: Launch logs whatever the work let escape.
            await attempt.Work;

            return await CancelAtRestAsync(id, stopping);
        }
        finally
        {
            lock (attempt)
            {
                live.Settle(id, attempt);
            }
        }
    }

    /// <summary>Why a run cannot be cancelled now, or null when it can.</summary>
    private static string? Uncancellable(Run? run) => run switch
    {
        null => "This run has already ended, so there is nothing to cancel.",
        _ when run.State.IsEnded() => "This run has already ended, so there is nothing to cancel.",
        _ when run.Steps[^1].State != RunStepState.Waiting =>
            "This run has started publishing its work, which is short, so it is left to finish: "
            + "publishing half of the work would be worse.",
        _ => null,
    };

    /// <summary>
    /// Records a cancel once the run's work is at rest: what the agent left committed and pushed,
    /// any draft closed, the step cancelled, the transcript closed. The steps after it stay waiting.
    /// </summary>
    private async Task<CancelResult?> CancelAtRestAsync(string id, CancellationToken stopping)
    {
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        // The run may have reached an ending of its own while the cancel waited for it — a step
        // that failed just before. That ending is what happened, so it is kept.
        if (run.State.IsEnded() || run.CurrentPosition is not { } position)
        {
            return RunCoordinator.CancelRefused("This run ended by itself before it could be cancelled.");
        }

        try
        {
            var step = run.Steps[position];
            string? commit = null;

            // A cancel between steps lands on one that never started, so there is nothing to commit.
            var started = step.StartedAt is not null;

            // Only an agent's step leaves work to keep. Prepare has made no working copy yet, a
            // person's step has nothing but the words it never got, and landing never started.
            if (started && step.Performer == RunPerformer.Agent && run.Directory is { Length: > 0 })
            {
                try
                {
                    // The application's token, not the run's: the run's is the one just cancelled.
                    commit = await steps.RecordCancelAsync(run, position, stopping);
                }
                catch (Exception ex)
                {
                    // Broad on purpose: whatever the agent left is still in the working copy, which
                    // is kept, and a cancel is a cancel whether or not its commit could be written.
                    logger.LogWarning(ex, "Run {RunId} could not commit what its {Step} step left", id, step.Name);
                }
            }

            // Straight to the draft rather than through the failure path's rule, which spares a
            // draft at landing: a cancel never reaches a landing that has started.
            var cancelled = started ? RunEdits.CancelledByAPerson : RunEdits.CancelledBeforeItStarted;
            var detail = DraftPullRequestUpkeep.MayHoldUnrecordedPullRequest(run, position)
                ? await draftPullRequests.CloseUnrecordedAsync(run, cancelled, stopping)
                : await draftPullRequests.CloseDraftAsync(run, cancelled, stopping);

            if (stepMoves.Moving(
                    id,
                    position,
                    StepEvent.Cancel,
                    detail,
                    otherChanges: current => current.Recording(position, commit, sessionId: null)) is null)
            {
                return runs.Find(id) is null
                    ? null
                    : RunCoordinator.CancelRefused("This run ended by itself before it could be cancelled.");
            }

            logger.LogInformation("Run {RunId} was cancelled at {Step}.", id, step.Name);

            return new CancelResult { Succeeded = true, Detail = $"The run was cancelled at {RunCoordinator.Name(step)}." };
        }
        finally
        {
            events.Close(id);
        }
    }
}
