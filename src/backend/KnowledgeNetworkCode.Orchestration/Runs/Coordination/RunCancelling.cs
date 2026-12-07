using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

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
    IOptionsMonitor<RunOptions> runOptions,
    TimeProvider time,
    ILogger<RunCancelling> logger)
{
    /// <summary>The cancel itself, with the run's one-writer slot already held by the caller.</summary>
    /// <remarks>
    /// The order is the point: the agent is ended first and its work left to come to rest, then
    /// what it left is committed, then the row records the cancel, and only then is the transcript
    /// closed — so nothing can publish into a transcript after it has been closed. The working
    /// copy is never released.
    /// <para>
    /// A cancel is a request, so it answers within <see cref="RunOptions.CancelWait"/>: the work
    /// left to come to rest can take minutes, and the person pressing Cancel should not. The
    /// checks above stay in the request; once the agent has been ended, the rest runs in the
    /// background task, which goes on by itself if the request has already answered.
    /// </para>
    /// </remarks>
    /// <param name="offerRoom">Offers the queue its room once the cancel is done or refused.</param>
    internal async Task<PersonActionResult?> CancelHeldAsync(string id, Action offerRoom, CancellationToken stopping)
    {
        LiveAttempt attempt;

        // The cancel's own background work, counted as under way from the moment it is accepted, so
        // nothing reads the run as at rest between the agent stopping and the cancel being recorded.
        var cancelling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // The request's own part holds the slot, so every ending before the task takes it over — a
        // refusal, or a store read that throws — gives it back here. The task releases it once it
        // owns the slot.
        var handedOff = false;

        try
        {
            if (runs.Find(id) is not { } run)
            {
                return null;
            }

            if (Uncancellable(run) is { } early)
            {
                return PersonActionResult.Refused(early);
            }

            attempt = live.AttemptFor(id, stopping);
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
                    live.Track(id, cancelling.Task);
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
                return PersonActionResult.Refused(refusal);
            }

            // Reaches the agent, not only the record: cancelling a streaming process kills its whole
            // process tree.
            try
            {
                await attempt.Source.CancelAsync();
            }
            catch
            {
                // The source was settled by the run ending in this instant, so nothing else would
                // settle the attempt.
                lock (attempt)
                {
                    live.Settle(id, attempt);
                }

                cancelling.TrySetResult();

                throw;
            }

            // Never faults, and holds the writer guard in its finally until it is done.
            var finishing = FinishAsync(id, attempt, offerRoom, cancelling, stopping);

            // The task owns the slot from here, so this request must not give it back.
            handedOff = true;

            try
            {
                return await finishing.WaitAsync(TimeSpan.FromSeconds(runOptions.CurrentValue.CancelWait), time);
            }
            catch (TimeoutException)
            {
                // The work is slow, so the request answers and the cancel goes on in the background.
                return new PersonActionResult
                {
                    Succeeded = true,
                    StillStopping = true,
                    Detail = "The run is being cancelled. It stops as soon as the work it is doing now ends.",
                };
            }
        }
        finally
        {
            if (!handedOff)
            {
                ReleaseWriter(id, offerRoom);
            }
        }
    }

    /// <summary>
    /// The rest of a cancel, run in the background once the request has stopped waiting: the work
    /// comes to rest, the cancel is recorded, the attempt settled, the writer released, the queue
    /// offered.
    /// </summary>
    /// <remarks>
    /// The wait for the work has no limit of its own. Each piece of a run's work ends within a
    /// limit of its own — Prepare 30 minutes, Land 45, the work after an agent step 30 — and the
    /// waits behind the clone gate and the board's gate are bounded too, so a cancel's own wait is
    /// bounded by them. The agent is killed by the cancel itself, and each git and gh call has its
    /// own timer.
    /// <para>
    /// The task never faults: whatever escapes is logged, as <see cref="RunWalking.Launch"/> does,
    /// so an unobserved task cannot crash anything.
    /// </para>
    /// </remarks>
    /// <param name="cancelling">Finished last, once the queue has been offered its room.</param>
    private async Task<PersonActionResult?> FinishAsync(
        string id, LiveAttempt attempt, Action offerRoom, TaskCompletionSource cancelling, CancellationToken stopping)
    {
        try
        {
            // Never faults: Launch logs whatever the work let escape.
            await attempt.Work;

            return await CancelAtRestAsync(id, stopping);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} could not finish being cancelled", id);

            return PersonActionResult.Refused("The cancel could not be recorded, so the run may not be cancelled.");
        }
        finally
        {
            lock (attempt)
            {
                live.Settle(id, attempt);
            }

            // Released only here, not by the request: while the cancel finishes, a second cancel,
            // an answer, a retry or a discard of the run is refused with the busy sentence, and the
            // queue does not start the run. The queue is offered once the guard is free.
            ReleaseWriter(id, offerRoom);

            cancelling.TrySetResult();
        }
    }

    /// <summary>Why a run cannot be cancelled now, or null when it can.</summary>
    internal static string? Uncancellable(Run? run) => run switch
    {
        null => "This run has already ended, so there is nothing to cancel.",
        _ when run.State.IsEnded() => "This run has already ended, so there is nothing to cancel.",
        _ when run.Steps[^1].State != RunStepState.Waiting =>
            "This run has started publishing its work, which is short, so it is left to finish: "
            + "publishing half of the work would be worse.",
        _ => null,
    };

    /// <summary>Gives the run's one-writer slot back and offers the queue its room.</summary>
    /// <remarks>
    /// A waiting run is skipped by the queue while it is being cancelled. When the cancel was
    /// refused, nothing else would offer it a place again until a run ends. When it succeeded, a
    /// run waiting for a person or paused has just given its place back, and no pass is under way
    /// to offer it.
    /// </remarks>
    private void ReleaseWriter(string id, Action offerRoom)
    {
        live.ReleaseWriter(id);
        offerRoom();
    }

    /// <summary>
    /// Records a cancel once the run's work is at rest: what the agent left committed and pushed,
    /// any draft closed, the step cancelled, the transcript closed. The steps after it stay waiting.
    /// </summary>
    private async Task<PersonActionResult?> CancelAtRestAsync(string id, CancellationToken stopping)
    {
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        // The run may have reached an ending of its own while the cancel waited for it — a step
        // that failed just before. That ending is what happened, so it is kept.
        if (run.State.IsEnded() || run.CurrentPosition is not { } position)
        {
            return PersonActionResult.Refused("This run ended by itself before it could be cancelled.");
        }

        // Recording a cancel is bounded: a commit or a GitHub close that hangs must not leave the
        // run half-cancelled forever. The limit ends the wait; the cancel is still recorded after.
        var limit = runOptions.CurrentValue.CancelRecordLimit;

        using var timed = new CancellationTokenSource(TimeSpan.FromMinutes(limit), time);
        using var recording = CancellationTokenSource.CreateLinkedTokenSource(stopping, timed.Token);

        try
        {
            var positions = Cancelling(run, position);
            var later = positions[^1];
            var step = run.Steps[later];
            string? commit = null;

            // A cancel between steps lands on one that never started, so there is nothing to commit.
            var started = positions.Any(at => run.Steps[at].StartedAt is not null);

            // Only an agent's step leaves work to keep. Prepare has made no working copy yet, a
            // person's step has nothing but the words it never got, and landing never started.
            if (started && positions.All(at => run.Steps[at].Performer == RunPerformer.Agent)
                && run.Directory is { Length: > 0 })
            {
                try
                {
                    // The application's token, not the run's: the run's is the one just cancelled.
                    commit = await steps.RecordCancelAsync(run, positions, recording.Token);
                }
                catch (Exception ex)
                {
                    // Broad on purpose: whatever the agent left is still in the working copy, which
                    // is kept, and a cancel is a cancel whether or not its commit could be written.
                    logger.LogWarning(ex, "Run {RunId} could not commit what its {Step} step left", id, step.Name);
                }
            }

            // The commit is not on the run yet, so the opening rule cannot see it.
            if (commit is not null && run.PullRequestNumber is null)
            {
                await draftPullRequests.OpenDraftAtEndingAsync(id, recording.Token);
                run = runs.Find(id) ?? run;
            }

            // Straight to the draft rather than through the failure path's rule, which spares a
            // draft at landing: a cancel never reaches a landing that has started.
            var cancelled = started ? RunEdits.CancelledByAPerson : RunEdits.CancelledBeforeItStarted;
            var unrecorded = DraftPullRequestUpkeep.MayHoldUnrecordedPullRequest(run, position);
            var detail = unrecorded
                ? await draftPullRequests.CloseUnrecordedAsync(run, cancelled, recording.Token)
                : await draftPullRequests.CloseDraftAsync(run, cancelled, recording.Token);

            // The close swallows its own failure and cannot tell the limit apart, so the call site
            // says it: a person is told to close the draft themselves rather than believing it shut.
            // Only when there is, or may be, a draft: a run with none has nothing to close.
            if (timed.IsCancellationRequested
                && !stopping.IsCancellationRequested
                && (run.PullRequestNumber is not null || unrecorded))
            {
                detail = $"{cancelled} The draft pull request could not be closed in time; close it on GitHub.";
            }

            var cancels = positions
                .Select(at => new StepMoveWrite { Position = at, Event = StepEvent.Cancel, Detail = detail })
                .ToList();

            if (stepMoves.MovingAll(
                    id,
                    cancels,
                    otherChanges: current => current.Recording(later, commit, sessionId: null)) is null)
            {
                return runs.Find(id) is null
                    ? null
                    : PersonActionResult.Refused("This run ended by itself before it could be cancelled.");
            }

            // Read again: the opening or the close above may have just saved a pull request.
            if (!recording.IsCancellationRequested
                && (runs.Find(id) ?? run) is { PullRequestNumber: { } number } current)
            {
                await draftPullRequests.RefreshDescriptionAsync(current, number, recording.Token);
            }

            logger.LogInformation("Run {RunId} was cancelled at {Step}.", id, step.Name);

            return new PersonActionResult { Succeeded = true, Detail = $"The run was cancelled at {RunCoordinator.Name(step)}." };
        }
        finally
        {
            events.Close(id);
        }
    }

    /// <summary>
    /// The steps a cancel ends: both reviewers of a round running together, or the one step the
    /// run rests at (ADR-013 §5).
    /// </summary>
    private static IReadOnlyList<int> Cancelling(Run run, int position)
    {
        if (ReviewPair.Containing(run, position) is not { } pair)
        {
            return [position];
        }

        var running = new[] { pair.First, pair.Second }
            .Where(at => run.Steps[at].State == RunStepState.Running)
            .ToList();

        return running.Count > 1 ? running : [position];
    }
}
