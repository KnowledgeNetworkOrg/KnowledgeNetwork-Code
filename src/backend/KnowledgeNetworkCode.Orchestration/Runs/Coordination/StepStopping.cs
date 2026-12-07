using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// Ends a run at a step, by a failure, by the tool stopping or the silence watch, or by the
/// account's allowance running out, and reports it to the project board when that moment is a
/// failure.
/// </summary>
public sealed class StepStopping(
    IRunStore runs,
    StepMoveRecording stepMoves,
    DraftPullRequestUpkeep draftPullRequests,
    IRunStatusReporter reporter,
    IRunEventHub events,
    LiveAttempts live,
    TimeProvider time,
    JudgeAsking judge,
    ILogger<StepStopping> logger)
{
    /// <summary>
    /// Ends a run whose background work threw outside any step, at the step it was sitting at, so it
    /// does not rest between two steps with nothing running and nothing to report.
    /// </summary>
    /// <remarks>
    /// Safe since #194: a step's ending and the loop's change to the list are one write, so the
    /// step the run rests on is the one the loop chose, and a retry from it skips nothing.
    /// <para>
    /// A cancel or the tool stopping is left to its own path — the cancel records itself once the
    /// work is at rest, and a restart ends the run as interrupted. A person's step already reached
    /// is left waiting: the run is not stuck, it is waiting to be answered. A run that has already
    /// ended, or gone, is left alone.
    /// </para>
    /// <para>
    /// <b>Never throws</b>: it is the last line of a background task, and a failure to record the
    /// failure must not fault the task a cancel awaits.
    /// </para>
    /// </remarks>
    internal async Task FailUnrecordedAsync(
        string runId, LiveAttempt attempt, Exception ex, CancellationToken stopping)
    {
        if (attempt.Token.IsCancellationRequested)
        {
            return;
        }

        try
        {
            if (runs.Find(runId) is not { CurrentPosition: { } position } run
                || run.State.IsEnded()
                || run.Steps[position] is { Performer: RunPerformer.Person, StartedAt: not null })
            {
                return;
            }

            await StopAsync(runId, position, $"The run failed between its steps: {ex.Message}", stopping);
        }
        catch (Exception recording)
        {
            logger.LogError(recording, "Run {RunId} failed, and its step could not be recorded either", runId);
        }
    }

    /// <summary>
    /// Records the tool stopping before a step began: a tool's or an agent's step is interrupted,
    /// and a person's step is marked reached, exactly as walking to it would have, so it can be
    /// answered after the restart.
    /// </summary>
    internal async Task InterruptBeforeAsync(string runId, int position, CancellationToken stopping)
    {
        if (runs.Find(runId) is not { } run || position >= run.Steps.Count)
        {
            return;
        }

        if (run.Steps[position].Performer == RunPerformer.Person)
        {
            runs.Update(runId, current => current.Waiting(position, time.GetUtcNow()));

            return;
        }

        await StopAsync(
            runId, position, "The tool stopped before this step began.", stopping, @event: StepEvent.Interrupt);
    }

    /// <summary>
    /// Ends a run at a step, by <see cref="StepEvent.Fail"/>, by <see cref="StepEvent.Interrupt"/>
    /// when the tool stopping or the silence watch ended it, or by
    /// <see cref="StepEvent.RunOutOfAllowance"/> when the account's allowance ran out. The steps
    /// after it stay waiting.
    /// </summary>
    /// <remarks>
    /// Only <see cref="StepEvent.Fail"/> tells the project board. It is told only if somebody asked
    /// for that — moving a card backwards because a machine had a bad minute, because an allowance
    /// ran out, or because a silent step was stopped is worse than leaving it where its owner put
    /// it, so that moment is unmapped by default. It is never told while the tool is stopping: a
    /// machine switching off is not the run failing, as <see cref="RunCoordinator.EndInterruptedRunsAsync"/>
    /// also holds. <see cref="DraftPullRequestUpkeep.CloseDraftIfAnyAsync"/> leaves the draft open for any event but
    /// <see cref="StepEvent.Fail"/>.
    /// <para>
    /// <paramref name="judgeFailure"/> is false only where the card itself is the reason no agent may
    /// start: the judge would be handed that card's words, so it must not be asked.
    /// </para>
    /// </remarks>
    internal async Task StopAsync(
        string runId,
        int position,
        string detail,
        CancellationToken stopping,
        string? commit = null,
        string? sessionId = null,
        StepRanWith? ranWith = null,
        StepEvent @event = StepEvent.Fail,
        TimeSpan slept = default,
        Func<Run, Run>? alsoChanging = null,
        IReadOnlyList<string>? filesCommittedApart = null,
        bool judgeFailure = true)
    {
        Run? judged = null;

        try
        {
            // An ending that committed has pushed, so the run may be seen elsewhere before its row
            // holds the commit. Land is left out: it opens its own pull request.
            if (commit is not null
                && !stopping.IsCancellationRequested
                && runs.Find(runId) is { } current
                && position < current.Steps.Count - 1)
            {
                await draftPullRequests.OpenDraftAtEndingAsync(runId, stopping);
            }

            detail = await draftPullRequests.CloseDraftIfAnyAsync(runId, position, detail, @event, stopping) + SleepClause(slept);

            var stopped = stepMoves.Moving(
                runId,
                position,
                @event,
                detail,
                otherChanges: run =>
                    (alsoChanging?.Invoke(run) ?? run)
                        .Recording(position, commit, sessionId, ranWith, filesCommittedApart: filesCommittedApart));

            if (stopped is null)
            {
                return;
            }

            // The last rebuild came before this step, so the draft would still say it had not run.
            // Not while stopping, when it could only be cancelled.
            if (stopped.PullRequestNumber is { } number
                && !stopping.IsCancellationRequested)
            {
                await draftPullRequests.RefreshDescriptionAsync(stopped, number, stopping);
            }

            // An allowance ending is not the card failing: the work is left where it is and the
            // board is not told, so a person can retry it once the window resets (#197).
            if (@event == StepEvent.RunOutOfAllowance)
            {
                logger.LogInformation(
                    "Run {RunId} ran out of allowance at {Step}, so the board was not told.",
                    runId,
                    stopped.Steps[position].Name);

                return;
            }

            // The same reason the draft is left open: a report sent now could only be cancelled on
            // its way to GitHub.
            if (stopping.IsCancellationRequested)
            {
                logger.LogInformation(
                    "Run {RunId} stopped with the tool, so the board was not told.", runId);

                return;
            }

            if (@event != StepEvent.Fail)
            {
                logger.LogInformation(
                    "Run {RunId} was interrupted at step {Position}, so the board was not told.",
                    runId,
                    position);

                return;
            }

            await reporter.ReportAsync(stopped, RunMoment.Failed, stopping);

            judged = stopped;
        }
        finally
        {
            // Every path that ends a run passes through here or through the successful landing, so
            // this is the one place a run that ends early closes the transcript out — whatever
            // happened on the way, or a watching tab waits forever for an end that never arrives.
            events.Close(runId);

            // A failure session records only, and a failure at Prepare has no working copy to judge
            // (ADR-014 §2, decision 5). The ending is written first, so the board already says Failed.
            if (judgeFailure && judged is not null && judged.Judge is not null && position != 0)
            {
                await JudgeFailureAsync(runId, position);
            }
        }
    }

    /// <summary>
    /// The aftermath of a round's failure, once both reviewers are recorded: the draft closed when
    /// the ending is a failure, the board told, the judge asked, and the transcript closed. It
    /// writes no move, because the pair's one write already recorded both endings (ADR-013 §5).
    /// </summary>
    internal async Task SettlePairAsync(
        string runId,
        int position,
        StepEvent @event,
        string detail,
        CancellationToken stopping,
        bool judgeFailure = true)
    {
        Run? judged = null;

        try
        {
            if (runs.Find(runId) is not { } stopped)
            {
                return;
            }

            await draftPullRequests.CloseDraftIfAnyAsync(runId, position, detail, @event, stopping);

            if (stopped.PullRequestNumber is { } number
                && position < stopped.Steps.Count - 1
                && !stopping.IsCancellationRequested)
            {
                await draftPullRequests.RefreshDescriptionAsync(stopped, number, stopping);
            }

            if (@event == StepEvent.RunOutOfAllowance)
            {
                logger.LogInformation(
                    "Run {RunId} ran out of allowance at {Step}, so the board was not told.",
                    runId,
                    stopped.Steps[position].Name);

                return;
            }

            if (stopping.IsCancellationRequested)
            {
                logger.LogInformation("Run {RunId} stopped with the tool, so the board was not told.", runId);

                return;
            }

            if (@event != StepEvent.Fail)
            {
                logger.LogInformation(
                    "Run {RunId} was interrupted at step {Position}, so the board was not told.", runId, position);

                return;
            }

            await reporter.ReportAsync(stopped, RunMoment.Failed, stopping);

            judged = stopped;
        }
        finally
        {
            events.Close(runId);

            if (judgeFailure && judged is not null && judged.Judge is not null && position != 0)
            {
                await JudgeFailureAsync(runId, position);
            }
        }
    }

    private async Task JudgeFailureAsync(string runId, int position)
    {
        if (live.TryGet(runId, out var attempt))
        {
            lock (attempt)
            {
                attempt.JudgingAfterEnd = true;
            }

            try
            {
                await judge.AskAsync(runId, JudgeMoment.AfterFailure, position, null, attempt.Token);
            }
            finally
            {
                lock (attempt)
                {
                    attempt.JudgingAfterEnd = false;
                }
            }

            return;
        }

        await judge.AskAsync(runId, JudgeMoment.AfterFailure, position, null, CancellationToken.None);
    }

    /// <summary>
    /// The sentence a step's ending carries when the machine slept during it, so the step's time
    /// does not read as a slow agent. Empty under a minute, because that is shorter than any sleep
    /// a person would have noticed.
    /// </summary>
    internal static string SleepClause(TimeSpan slept)
    {
        if (slept < TimeSpan.FromMinutes(1))
        {
            return string.Empty;
        }

        var minutes = (long)slept.TotalMinutes;
        var hours = minutes / 60;
        var rest = minutes % 60;

        return hours > 0
            ? $" The machine slept for {hours}h {rest}m during this step."
            : $" The machine slept for {rest}m during this step.";
    }
}
