using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// The trial merge before Land, then landing or inserting a Resolve.
/// </summary>
public sealed class RunLanding(
    ILandingStep landing,
    IBaseMerge baseMerge,
    IRunStore runs,
    StepMoveRecording stepMoves,
    DraftPullRequestUpkeep draftPullRequests,
    ReviewCommentPosting reviewComment,
    IRunStatusReporter reporter,
    IRunEventHub events,
    LiveAttempts live,
    StepStopping stepStopping,
    StepCommitPoints commitPoints,
    JudgeAsking judge,
    ILogger<RunLanding> logger,
    JudgePauses judgePauses,
    RoundEnding roundEnding,
    LoopDecisionLog loopLog)
{
    /// <summary>
    /// The trial merge before Land: lands when the branch is clean, inserts a Resolve when it
    /// conflicts and rounds are left, and stops at a decision when they are used up (ADR-008 §3, #167).
    /// </summary>
    /// <remarks>
    /// The merge is tried on the machine rather than asked of GitHub, which computes
    /// <c>mergeable</c> in the background and can still read "unknown". A trial always aborts its
    /// merge, so no merge commit is added to a branch that does not need one; the Resolve merges
    /// the base again at its own start.
    /// </remarks>
    /// <returns>Whether the walk carries on, which it does only to run an inserted Resolve.</returns>
    internal async Task<bool> LandOrResolveAsync(
        string runId, Run run, LiveAttempt attempt, string card, CancellationToken stopping)
    {
        var land = run.Steps.Count - 1;

        // Every path reaches Land waiting, a retried one included (#270). One that did not would
        // have its Start refused and sit running where no cancel reaches it, so it fails, said.
        if (run.Steps[land].State != RunStepState.Waiting)
        {
            await stepStopping.StopAsync(
                runId,
                land,
                $"Land was {run.Steps[land].State} when the run reached it, not waiting, so nothing was "
                    + "published. Retry it to try again.",
                stopping);

            return false;
        }

        HeldFilesRead read;

        try
        {
            read = await roundEnding.HeldFilesAsync(run, card, attempt, stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            await stepStopping.InterruptBeforeAsync(runId, land, stopping);

            return false;
        }
        catch (OperationCanceledException) when (live.PersonCancelled(attempt.Token, stopping))
        {
            return false;
        }

        if (read.Unreadable is { } unreadable)
        {
            logger.LogWarning("Run {RunId} could not check its locked files before landing: {Reason}", runId, unreadable);

            await stepStopping.StopAsync(
                runId,
                land,
                "Whether the locked files differ from the version the person allowed could not be "
                    + $"checked, so nothing was published. {unreadable}",
                stopping);

            return false;
        }

        var held = read.Files;

        // A Land the person continued without resolution runs without a trial.
        if (!LoopRules.TriesBeforeLand(run))
        {
            if (await JudgeBeforeLandAsync(runId, run, held, attempt, stopping) is { } paused)
            {
                await roundEnding.ReachAsync(runId, paused, stopping, card);

                return false;
            }

            await LandAsync(runId, attempt, card, stopping);

            return false;
        }

        IReadOnlyList<string> conflicted;

        try
        {
            conflicted = await baseMerge.TrialAsync(run, attempt.Token);
        }
        catch (GitCommandException ex)
        {
            // The same shape as a failed push: nothing was published, and a retry tries again.
            logger.LogWarning(ex, "Run {RunId} could not check its branch against {Base}", runId, run.BaseBranch);

            await stepStopping.StopAsync(
                runId,
                land,
                $"Whether this branch conflicts with {run.BaseBranch} could not be checked, so "
                    + $"nothing was published. {ex.Explanation}",
                stopping);

            return false;
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The tool stopping cut the trial short. Recording the Land as interrupted here keeps the
            // run retryable, exactly as the stop just before Land does when there is no trial.
            logger.LogInformation("Run {RunId} stopped with the tool while it checked its branch.", runId);

            await stepStopping.InterruptBeforeAsync(runId, land, stopping);

            return false;
        }
        catch (Exception) when (live.PersonCancelled(attempt.Token, stopping))
        {
            return false;
        }

        var decision = LoopRules.AfterTrial(run, conflicted);

        if (decision.Change is not { } change)
        {
            if (await JudgeBeforeLandAsync(runId, run, held, attempt, stopping) is { } paused)
            {
                await roundEnding.ReachAsync(runId, paused, stopping, card);

                return false;
            }

            await LandAsync(runId, attempt, card, stopping);

            return false;
        }

        try
        {
            runs.Update(runId, current => current.Applying(change));
        }
        catch (InvalidOperationException ex)
        {
            // Nothing else in this process would move the run again, so it is failed at Land
            // rather than left sitting until the next start (#194).
            logger.LogError(ex, "Run {RunId} could not write what its trial merge decided", runId);

            await stepStopping.StopAsync(
                runId,
                land,
                "The run's list changed while its branch was checked against "
                    + $"{run.BaseBranch}, so what follows could not be written. Nothing was published.",
                stopping);

            return false;
        }

        // The outside world catches up after the write, so a person waiting at the decision reads
        // its reason in the pull request's account of the run (#194, #268).
        await draftPullRequests.KeepPullRequestCurrentAsync(runId, change.InsertAfterPosition, stopping, card);

        // The trial is where the Land loop's round, or the round before Land, ends (ADR-014 §2). A
        // question is reached only once the pull request shows why the run stopped; a decision
        // directly before the Resolve stops the walk there rather than letting it resolve.
        if (await roundEnding.EndAsync(
            runId,
            new RoundEnd
            {
                FollowedPosition = change.InsertAfterPosition,
                Ended = run,
                Decision = decision,
                Round = new JudgeRound(RunStepOrigin.LandLoop, change.Added.FirstOrDefault()?.Round),
                EndsARound = true,
                JudgeRuns = true,
                Held = held,
            },
            attempt,
            card,
            stopping))
        {
            return false;
        }

        if (decision.Outcome == LoopOutcome.Again)
        {
            if (decision.Kind == LoopDecisionKind.LandReviewsAdded)
            {
                loopLog.LogAfterStep(runId, run.Steps[change.InsertAfterPosition], decision);
            }
            else
            {
                logger.LogInformation(
                    "Run {RunId} resolves its conflict with {Base} before landing.", runId, run.BaseBranch);
            }

            return true;
        }

        logger.LogInformation("Run {RunId} decides at a Decide step after {Position}.", runId, change.InsertAfterPosition);

        return false;
    }

    /// <summary>
    /// Runs the before-Land session and writes its questions and held files as a pause directly
    /// before Land. Null when there is nothing to ask, so Land may publish.
    /// </summary>
    private async Task<JudgePause?> JudgeBeforeLandAsync(
        string runId,
        Run run,
        IReadOnlyList<HeldFileFact> held,
        LiveAttempt attempt,
        CancellationToken stopping)
    {
        IReadOnlyList<JudgeQuestion> asked = [];

        if (run.Judge is not null)
        {
            asked = await judge.AskAsync(runId, JudgeMoment.BeforeLand, run.Steps.Count - 2, null, attempt.Token);
        }

        if (runs.Find(runId) is not { } current)
        {
            return null;
        }

        return judgePauses.BeforeLand(runId, current, asked, held);
    }

    /// <summary>
    /// The <c>land</c> step: pushes the branch and opens the pull request.
    /// </summary>
    /// <remarks>
    /// Reached only when every step before it succeeded, because a failure returns out of the run
    /// before this. Landing checks that for itself as well — it is the one step that makes work
    /// public, so it does not take its caller's word for whether it should.
    /// </remarks>
    private async Task LandAsync(
        string runId, LiveAttempt attempt, string card, CancellationToken stopping)
    {
        if (runs.Find(runId) is not { } walked)
        {
            // Discarded while the agent steps were running. Nothing left to publish or report to.
            return;
        }

        var land = walked.Steps.Count - 1;

        // Read before the lock, since nothing may be awaited inside one.
        var startCommit = await commitPoints.StartingPointAsync(walked, attempt);

        // The tool stopping cut the read short, and landing is left to begin after the restart.
        if (stopping.IsCancellationRequested)
        {
            logger.LogInformation("Run {RunId} stopped with the tool before it landed.", runId);

            await stepStopping.InterruptBeforeAsync(runId, land, stopping);

            return;
        }

        Run finished;

        // Land is always the last step. It starts under the lock a cancel takes to check that it
        // has not, so a cancel that got there first keeps landing from ever starting.
        lock (attempt)
        {
            if (attempt.Cancelling)
            {
                return;
            }

            if (stepMoves.Moving(runId, land, StepEvent.Start, startCommit: startCommit) is { } started)
            {
                finished = started;
            }
            else
            {
                return;
            }
        }

        LandingResult result;

        try
        {
            result = await landing.RunAsync(finished, attempt.Token, card);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            await stepStopping.StopAsync(
                runId, land, "The application stopped before the work could be published.", stopping, @event: StepEvent.Interrupt);

            return;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} failed while landing", runId);

            await stepStopping.StopAsync(runId, land, $"The work could not be published: {ex.Message}", stopping);

            return;
        }

        if (!result.Succeeded)
        {
            logger.LogInformation("Run {RunId} could not land: {Detail}", runId, result.Detail);

            // A pull request landing found but could not finish is saved with the ending, or the
            // board loses its link and Discard cannot close it (#194).
            await stepStopping.StopAsync(
                runId,
                land,
                result.Detail,
                stopping,
                alsoChanging: result.PullRequestNumber is { } adopted
                    ? run => run with { PullRequestNumber = adopted, PullRequestUrl = result.PullRequestUrl }
                    : null);

            return;
        }

        var landCommit = await commitPoints.LandedAtAsync(finished);

        var landed = stepMoves.Moving(
            runId,
            land,
            StepEvent.Finish,
            result.Detail,
            otherChanges: run => (run with
            {
                PullRequestNumber = result.PullRequestNumber,
                PullRequestUrl = result.PullRequestUrl,
            })
            .Recording(land, landCommit, sessionId: null));

        // Only when there is something to review. A run that correctly published nothing has not
        // produced anything for a person to look at, so saying it had would be a lie on the board.
        if (landed is not null && result.PullRequestNumber is { } number)
        {
            // Landing built the description while its own step was still running, so the run block
            // it left names the landing step as running. Rebuilt here from the finished run, so a
            // computer with no record draws the landing step done with its sentence.
            await draftPullRequests.RefreshDescriptionAsync(landed, number, stopping, card);

            // The comment is the second half of publishing: after the description it points at,
            // and before the board says the pull request is open. The description is written once
            // more when this pass posted it, so it can name the comment's address, which does not
            // exist until then.
            var hadRecord = landed.ReviewComment is not null;

            await reviewComment.PostAsync(runId, landed, stopping);

            if (!hadRecord
                && runs.Find(runId) is { } posted
                && PullRequestWords.PointsAtTheComment(posted.ReviewComment))
            {
                await draftPullRequests.RefreshDescriptionAsync(posted, number, stopping, card);
            }

            await reporter.ReportAsync(landed, RunMoment.PullRequestOpened, attempt.Token);
        }
        else if (landed is not null && walked.PullRequestNumber is { } closedDraft)
        {
            // Nothing was published, so the draft was closed and the run holds no number now; the
            // closed draft must still say the run finished.
            await draftPullRequests.RefreshDescriptionAsync(landed, closedDraft, stopping, card);
        }

        logger.LogInformation("Run {RunId} finished. {Detail}", runId, result.Detail);

        // The run is over. A tab still watching its transcript needs to be told so, rather than
        // sit open waiting for a live tail that will now never arrive.
        events.Close(runId);

        // The ending is written first, so the board shows the run finished at once; the session
        // keeps the run's place until it ends (ADR-014 §2, decision 4).
        if (landed is not null && walked.Judge is not null)
        {
            await JudgeAfterEndAsync(runId, land, attempt);
        }
    }

    private async Task JudgeAfterEndAsync(string runId, int land, LiveAttempt attempt)
    {
        lock (attempt)
        {
            attempt.JudgingAfterEnd = true;
        }

        try
        {
            await judge.AskAsync(runId, JudgeMoment.AfterSuccess, land, null, attempt.Token);
        }
        finally
        {
            lock (attempt)
            {
                attempt.JudgingAfterEnd = false;
            }
        }
    }
}
