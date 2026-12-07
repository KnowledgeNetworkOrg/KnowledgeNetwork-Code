using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// Launches a run's work and walks its steps from a working copy to a pull request.
/// </summary>
public sealed class RunWalking(
    IRunStore runs,
    ITaskBriefBuilder briefs,
    IAgentStepRunner steps,
    SilenceWatchLoop silenceLoop,
    LoopDecisionLog loopLog,
    StepMoveRecording stepMoves,
    DraftPullRequestUpkeep draftPullRequests,
    IRunStatusReporter reporter,
    IRunEventHub events,
    LiveAttempts live,
    IMachinePower power,
    IOptionsMonitor<RunOptions> runOptions,
    TimeProvider time,
    StepStopping stepStopping,
    RunWorkspaces workspaces,
    RunLanding landing,
    StepCommitPoints commitPoints,
    JudgeAsking judge,
    ILogger<RunWalking> logger,
    JudgePauses judgePauses,
    RoundEnding roundEnding,
    ReviewRoundEnding reviewRounds)
{
    /// <summary>
    /// Starts a run's background work under its attempt, and settles the attempt once that work is
    /// at rest and the run has ended.
    /// </summary>
    /// <remarks>
    /// The work always begins, even when a cancel or the tool stopping got there first: it meets
    /// the cancelled token itself and records the step it was about to take (STEP_MOVES_SPEC.md §4,
    /// C3), and after an answer it applies a decision's choice before anything else. A task cancelled
    /// before it began would skip both.
    /// <para>
    /// A run's place is taken when it starts and given back when it ends, not by the pass. An
    /// answer's run already holds its place; a retry starts even when every place is taken. When the
    /// work ends, the queue is offered its room.
    /// </para>
    /// </remarks>
    internal void Launch(
        string runId, LiveAttempt attempt, Func<Task> work, Action offerRoom, CancellationToken stopping)
    {
        attempt.Work = Task.Run(async () =>
        {
            try
            {
                await work();
            }
            catch (Exception ex)
            {
                // The work records its own failures on a step, so one that reaches here escaped the
                // bookkeeping itself. Nothing else awaits this task but a cancel, so it is said here
                // rather than lost — and the run is failed at the step it rests on rather than left
                // with nothing running and nothing to answer.
                logger.LogError(ex, "Run {RunId} ended its work with an error that no step recorded", runId);

                await stepStopping.FailUnrecordedAsync(runId, attempt, ex, stopping);
            }
            finally
            {
                live.SettleIfEnded(runId, attempt);

                offerRoom();
            }
        });

        live.Track(runId, attempt.Work);
    }

    /// <summary>
    /// A newly started run: a working copy first, then its steps.
    /// </summary>
    /// <remarks>
    /// One background task rather than one per step, because the steps are strictly sequential — each one
    /// is handed what the last one produced — and because a run that is abandoned halfway needs
    /// exactly one thing to stop.
    /// </remarks>
    internal async Task WorkAsync(string runId, LiveAttempt attempt, CancellationToken stopping)
    {
        if (runs.Find(runId) is { } starting)
        {
            // Before the copy rather than after it. Somebody watching the project board should see
            // the card taken the moment the tool takes it, not minutes later when a first clone of
            // a large repository has finally finished.
            await reporter.ReportAsync(starting, RunMoment.Started, stopping);
        }

        if (!await workspaces.PrepareAsync(runId, stopping))
        {
            return;
        }

        await ContinueAsync(runId, RunWorkspaces.PreparePosition + 1, attempt, stopping);
    }

    /// <summary>
    /// Walks a run's steps from a position, then lands.
    /// </summary>
    /// <remarks>
    /// The one path from a working copy to a pull request: a run started fresh and a run carried on
    /// after a person's answer both come through here, so the two cannot drift apart. Reading the
    /// card again rather than keeping a brief in memory is what makes that true across a restart.
    /// </remarks>
    internal async Task ContinueAsync(string runId, int from, LiveAttempt attempt, CancellationToken stopping)
    {
        var run = runs.Find(runId);

        if (run is null)
        {
            // Discarded before this was reached. There is nothing left to report into.
            return;
        }

        TaskBrief brief;

        try
        {
            brief = await briefs.BuildAsync(run, attempt.Token);
        }
        catch (Exception) when (live.PersonCancelled(attempt.Token, stopping))
        {
            // The cancel records the step this was about to take.
            return;
        }
        catch (Exception) when (stopping.IsCancellationRequested)
        {
            // The tool stopping, not an unreadable card (STEP_MOVES_SPEC.md §4, C3). The brief is
            // built after every loop has added its steps, so this is the step the run would really
            // have taken next.
            logger.LogInformation("Run {RunId} stopped with the tool while its brief was built.", runId);

            await stepStopping.InterruptBeforeAsync(runId, from, stopping);

            return;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} could not read its card", runId);

            // Charged to the step the run was about to take, which is the one that reads the card.
            await stepStopping.StopAsync(runId, from, $"The card could not be read: {ex.Message}", stopping);

            return;
        }

        if (!brief.WrittenByTrustedWriter)
        {
            var approval = OutsideCardApproval.Of(run, brief.CardVersion);

            if (approval == OutsideCardApprovalResult.Dropped)
            {
                await stepStopping.StopAsync(
                    runId,
                    from,
                    "The person chose not to run a card written by someone outside the repository.",
                    stopping,
                    judgeFailure: false);

                return;
            }

            if (approval != OutsideCardApprovalResult.Allowed)
            {
                // A pause can only be put before a step that has not begun. A retried step is already
                // running, so it stops instead and tells the person to run the card again.
                if (from >= run.Steps.Count || run.Steps[from].State != RunStepState.Waiting)
                {
                    await stepStopping.StopAsync(
                        runId,
                        from,
                        "This card was written by someone outside the repository, and you have not allowed it as it reads now. Run the card again to be asked.",
                        stopping,
                        judgeFailure: false);

                    return;
                }

                var sentence = OutsideCardSentence(brief, approval == OutsideCardApprovalResult.EditedSinceAllowed);

                if (judgePauses.BeforeStep(runId, run, from, sentence, brief.CardVersion, brief.CardText) is not { } pause)
                {
                    return;
                }

                await roundEnding.ReachAsync(runId, pause, stopping, brief.CardText);

                return;
            }
        }

        await RunStepsAsync(runId, from, brief, attempt, stopping);
    }

    internal static string OutsideCardSentence(TaskBrief brief, bool edited)
    {
        var writer = brief.CardWriter is { Length: > 0 } login ? login : "an account that no longer exists";

        return edited
            ? $"This card was opened by {writer}, who is outside the repository, and its text changed after you allowed it. Allow runs it as it reads now. Drop ends the run."
            : $"This card was opened by {writer}, who is outside the repository. Allow runs it as it reads now. Drop ends the run.";
    }

    /// <summary>
    /// The agent's and the person's steps, in order, then landing.
    /// </summary>
    /// <remarks>
    /// A person's step is where the run stops: the step is left waiting and the run idle, and
    /// nothing here picks it up again — only <see cref="IRunCoordinator.AnswerAsync"/> does that, and
    /// a machine never answers its own gate.
    /// <para>
    /// A person's cancel is the other thing that stops it. A step whose agent it ended records
    /// nothing; one whose agent had finished records its result, and the run stops before the next.
    /// The cancel records the rest once this has come to rest.
    /// </para>
    /// </remarks>
    private async Task RunStepsAsync(
        string runId, int from, TaskBrief brief, LiveAttempt attempt, CancellationToken stopping)
    {
        var run = runs.Find(runId);

        if (run is null)
        {
            return;
        }

        var card = brief.CardText;

        // Every step between the first, prepare, and the last, land, is decided by its kind. The
        // loops insert steps after the one that just ran (ADR-008), so the end of the list
        // is read from the run as it stands after each step, never from the list it started with.
        var position = from;

        while (position < run.Steps.Count)
        {
            if (live.PersonCancelled(attempt.Token, stopping))
            {
                return;
            }

            // Land is the last step. The base branch is tried before it is reached: a conflict
            // inserts a Resolve at this very position, and the walk carries on from it; otherwise
            // the run lands.
            if (position == run.Steps.Count - 1)
            {
                if (!await landing.LandOrResolveAsync(runId, run, attempt, card, stopping))
                {
                    return;
                }

                if (runs.Find(runId) is not { } afterTrial)
                {
                    return;
                }

                run = afterTrial;

                continue;
            }

            if (run.Steps[position].Performer == RunPerformer.Person)
            {
                logger.LogInformation(
                    "Run {RunId} waits at {Step} for a person.", runId, run.Steps[position].Name);

                runs.Update(runId, current => current.Waiting(position, time.GetUtcNow()));

                return;
            }

            if (ReviewPair.At(run, position) is { } pair)
            {
                var walkedPair = await RunReviewRoundAsync(runId, run, pair, brief, attempt, stopping, card);

                if (walkedPair is null)
                {
                    return;
                }

                run = walkedPair.Value.Run;
                position = walkedPair.Value.NextPosition;

                continue;
            }

            // A step already Running at the position the walk begins from was started by a retry
            // (never a Land, which a retry sends back to waiting):
            // its starting point is recorded and it was already moved, so it is run as it stands
            // rather than read for a starting point and started again. Nothing else reaches a
            // running step here — a fresh run and an answer both continue from a waiting step.
            RunStep step;
            Run current;

            if (run.Steps[position].State == RunStepState.Running)
            {
                current = run;
                step = run.Steps[position];
            }
            else
            {
                var startCommit = await commitPoints.StartingPointAsync(run, attempt);

                // The read is the one wait between the check above and the start, so a cancel that
                // arrived during it still lands on this step before it began.
                if (live.PersonCancelled(attempt.Token, stopping))
                {
                    return;
                }

                // So does the tool stopping, which also cut the read short. Starting the step anyway
                // would record it with no starting point, and nothing could retry it from one.
                if (stopping.IsCancellationRequested)
                {
                    logger.LogInformation(
                        "Run {RunId} stopped with the tool before {Step} began.", runId, run.Steps[position].Name);

                    await stepStopping.InterruptBeforeAsync(runId, position, stopping);

                    return;
                }

                // Null when the run was discarded mid-run, and there is nothing left to report into,
                // or when the move was refused, which is logged.
                if (stepMoves.Moving(runId, position, StepEvent.Start, startCommit: startCommit) is not { } started)
                {
                    return;
                }

                current = started;
                step = started.Steps[position];
            }

            if (step.Kind is not (RunStepKind.Plan or RunStepKind.Edit or RunStepKind.Check or RunStepKind.Review))
            {
                // Refused here, once the run is under way, rather than at start: the list was
                // runnable in shape, and failing the step says exactly where it stopped.
                await stepStopping.StopAsync(
                    runId, position, $"This tool cannot run a step of kind {step.Kind} yet.", stopping);

                return;
            }

            // A sleep during this step is measured from here, so a step that ran while the machine
            // slept says so rather than reading as a slow agent. Prepare and Land never reach here.
            var asleep = power.Read();

            var options = runOptions.CurrentValue;
            var noteMinutes = options.SilenceNoteMinutes;
            var stopMinutes = options.SilenceStopMinutes;

            using var silenced = CancellationTokenSource.CreateLinkedTokenSource(attempt.Token);
            using var until = new CancellationTokenSource();

            var watch = new SilenceWatch(noteMinutes, stopMinutes, events.Published(runId, position), power.Read());

            var watching = silenceLoop.WatchSilenceAsync(runId, position, noteMinutes, watch, silenced, until.Token);

            AgentStepResult result;

            try
            {
                try
                {
                    result = await steps.RunAsync(current, position, brief, silenced.Token, stopping);
                }
                finally
                {
                    // Before the step's ending is recorded, or a poll could write over its sentence.
                    await until.CancelAsync();

                    await watching;
                }
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                await stepStopping.StopAsync(
                    runId,
                    position,
                    "The application stopped before the step finished.",
                    stopping,
                    @event: StepEvent.Interrupt,
                    slept: power.Read().SleptSince(asleep));

                return;
            }
            catch (Exception) when (watch.Stopped)
            {
                await stepStopping.StopAsync(
                    runId,
                    position,
                    $"No word from the agent for {SilenceWatchLoop.Minutes(stopMinutes)}, so this step was stopped.",
                    stopping,
                    @event: StepEvent.Interrupt,
                    slept: power.Read().SleptSince(asleep));

                return;
            }
            catch (Exception) when (live.PersonCancelled(attempt.Token, stopping))
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Run {RunId} failed during {Step}", runId, step.Name);

                await stepStopping.StopAsync(
                    runId,
                    position,
                    $"The {RunCoordinator.Name(step)} step could not be run: {ex.Message}",
                    stopping,
                    slept: power.Read().SleptSince(asleep));

                return;
            }

            if (watch.Stopped)
            {
                await stepStopping.StopAsync(
                    runId,
                    position,
                    $"No word from the agent for {SilenceWatchLoop.Minutes(stopMinutes)}, so this step was stopped.",
                    stopping,
                    @event: StepEvent.Interrupt,
                    slept: power.Read().SleptSince(asleep));

                return;
            }

            // The loop that owns this step decides what its ending means, and why a Check it ends as
            // fix requested is not Failed (ADR-008 §3).
            var decision = LoopRules.AfterStepEnded(current, position, result);

            if (!result.Succeeded && decision.Outcome == LoopOutcome.Passes)
            {
                logger.LogInformation("Run {RunId} stopped at {Step}: {Detail}", runId, step.Name, result.Detail);

                await stepStopping.StopAsync(
                    runId,
                    position,
                    result.Detail,
                    stopping,
                    result.Commit,
                    result.SessionId,
                    result.RanWith,
                    result.Outcome == AgentOutcome.OutOfAllowance
                        ? StepEvent.RunOutOfAllowance
                        : StepEvent.Fail,
                    slept: power.Read().SleptSince(asleep),
                    filesCommittedApart: result.FilesCommittedApart);

                return;
            }

            // The loop's change is written with the ending that decided it, so a run stopped
            // between two steps has the whole list the loop chose (#194, #268).
            Run? ended;

            try
            {
                ended = stepMoves.Moving(
                    runId,
                    position,
                    decision.EndsAsFixRequested ? StepEvent.RequestFix : StepEvent.Finish,
                    (decision.SentenceAdded is { } sentence ? $"{result.Detail} {sentence}" : result.Detail)
                        + StepStopping.SleepClause(power.Read().SleptSince(asleep)),
                    otherChanges: run =>
                    {
                        var recorded = run.Recording(
                            position, result.Commit, result.SessionId, result.RanWith, result.CheckVerdict,
                            result.FilesCommittedApart, result.Verdict, result.Findings, result.Flag,
                            decision.LeftNitsAtCutoff ? true : null);

                        if (decision.Change is not { } change)
                        {
                            return recorded;
                        }

                        var applied = recorded.Applying(change);

                        // The decision's id exists only now, and its questions are numbered from it.
                        return decision.ReviewerQuestions is { Count: > 0 } questions
                            ? applied.WithStep(
                                change.InsertAfterPosition + 1,
                                added => added with { Concerns = LoopRules.ConcernsOfQuestions(added.Id, questions) })
                            : applied;
                    });
            }
            catch (InvalidOperationException ex)
            {
                // One write, so a change that no longer fits the list leaves the step running.
                // Recording the ending alone stops the run rather than leaving it for the next
                // start to guess at (#194, #268).
                logger.LogError(
                    ex, "Run {RunId} could not write {Step}'s ending with its loop's change", runId, step.Name);

                await stepStopping.StopAsync(
                    runId,
                    position,
                    $"{result.Detail} The run's list changed while it worked, so what follows could "
                        + "not be written.",
                    stopping,
                    result.Commit,
                    result.SessionId,
                    result.RanWith,
                    slept: power.Read().SleptSince(asleep),
                    alsoChanging: run => run.Recording(
                        position, null, null, checkVerdict: result.CheckVerdict, verdict: result.Verdict,
                        findings: result.Findings, flag: result.Flag,
                        endedAtNitCutoff: decision.LeftNitsAtCutoff ? true : null),
                    filesCommittedApart: result.FilesCommittedApart);

                return;
            }

            if (ended is null)
            {
                return;
            }

            if (decision.Change is not null)
            {
                loopLog.LogAfterStep(runId, step, decision);
            }

            // After the write: a review that ends the run has its findings in the pull request's
            // description already, and an open draft shows the failing Check or the pause before the
            // run stops on it (#195).
            var upkeepLimit = runOptions.CurrentValue.AfterStepLimit;

            using (var upkeepTimed = new CancellationTokenSource(TimeSpan.FromMinutes(upkeepLimit), time))
            using (var upkeep = CancellationTokenSource.CreateLinkedTokenSource(stopping, upkeepTimed.Token))
            {
                await draftPullRequests.KeepPullRequestCurrentAsync(runId, position, upkeep.Token, card);

                // The upkeep treats a cancelled token as a quiet stop, so only here can its limit be seen.
                if (upkeepTimed.IsCancellationRequested && !stopping.IsCancellationRequested)
                {
                    logger.LogWarning(
                        "Run {RunId} ran out of time keeping its pull request current after {Step}",
                        runId,
                        step.Name);
                }
            }

            // The end of a round: the judge's session, the locked files still unanswered, one pause,
            // and a decision the round added. When the round changed nothing and Land is next, the
            // BeforeLand session is the round's, so it does not run twice with only the trial
            // between; the pause for a held file is still written here.
            bool endedAtAPause;

            try
            {
                endedAtAPause = await roundEnding.EndAsync(
                    runId,
                    new RoundEnd
                    {
                        FollowedPosition = position,
                        Ended = ended,
                        Decision = decision,
                        Round = decision.Loop is { } loop ? new JudgeRound(loop, step.Round) : null,
                        EndsARound = LoopRules.EndsARound(ended, position),
                        JudgeRuns = !(decision.Change is null && position + 1 == ended.Steps.Count - 1),
                        Held = null,
                    },
                    attempt,
                    card,
                    stopping);
            }
            catch (OperationCanceledException) when (
                live.PersonCancelled(attempt.Token, stopping) || stopping.IsCancellationRequested)
            {
                // The step is already written as ended, so a cancel here records no interruption.
                return;
            }

            if (endedAtAPause)
            {
                return;
            }

            if (decision.Outcome == LoopOutcome.AskThePerson)
            {
                return;
            }

            if (runs.Find(runId) is not { } walked)
            {
                return;
            }

            run = walked;
            position++;
        }
    }

    private enum PairStop
    {
        None,
        Silence,
        Stopping,
        Cancelled,
        Failed,
    }

    private sealed record PairedReview(ReviewRead? Read, AgentStepResult? Ending, PairStop Stop);

    /// <summary>
    /// Runs a round's two reviewers side by side, seals them in list order, and records both
    /// endings with the round's one decision in one write (ADR-013 §5).
    /// </summary>
    /// <returns>The run after the write and where the walk goes next, or null when the run ended.</returns>
    private async Task<(Run Run, int NextPosition)?> RunReviewRoundAsync(
        string runId,
        Run run,
        (int First, int Second) pair,
        TaskBrief brief,
        LiveAttempt attempt,
        CancellationToken stopping,
        string card)
    {
        var (first, second) = pair;
        var runFirst = !run.Steps[first].State.IsDone();
        var runSecond = !run.Steps[second].State.IsDone();

        if (!runFirst && !runSecond)
        {
            return (run, second + 1);
        }

        if ((runFirst && run.Steps[first].State != RunStepState.Running)
            || (runSecond && run.Steps[second].State != RunStepState.Running))
        {
            var startCommit = await commitPoints.StartingPointAsync(run, attempt);

            if (live.PersonCancelled(attempt.Token, stopping))
            {
                return null;
            }

            if (stopping.IsCancellationRequested)
            {
                logger.LogInformation(
                    "Run {RunId} stopped with the tool before its reviewers began.", runId);

                await stepStopping.InterruptBeforeAsync(runId, first, stopping);

                return null;
            }

            var starts = new List<StepMoveWrite>();

            if (runFirst && run.Steps[first].State != RunStepState.Running)
            {
                starts.Add(new StepMoveWrite
                {
                    Position = first,
                    Event = StepEvent.Start,
                    StartCommit = startCommit,
                });
            }

            if (runSecond && run.Steps[second].State != RunStepState.Running)
            {
                starts.Add(new StepMoveWrite
                {
                    Position = second,
                    Event = StepEvent.Start,
                    StartCommit = startCommit,
                });
            }

            if (stepMoves.MovingAll(runId, starts) is not { } started)
            {
                return null;
            }

            run = started;
        }

        var asleep = power.Read();

        var options = runOptions.CurrentValue;
        var noteMinutes = options.SilenceNoteMinutes;
        var stopMinutes = options.SilenceStopMinutes;

        async Task<PairedReview?> RunOneAsync(int position)
        {
            using var silenced = CancellationTokenSource.CreateLinkedTokenSource(attempt.Token);
            using var until = new CancellationTokenSource();

            var watch = new SilenceWatch(
                noteMinutes, stopMinutes, events.Published(runId, position), power.Read());

            var watching = silenceLoop.WatchSilenceAsync(
                runId, position, noteMinutes, watch, silenced, until.Token, note: false);

            try
            {
                var read = await steps.RunReviewAsync(
                    run, position, brief, silenced.Token, stopping);

                if (watch.Stopped)
                {
                    return new PairedReview(
                        null,
                        new AgentStepResult
                        {
                            Succeeded = false,
                            Detail = $"No word from the agent for {SilenceWatchLoop.Minutes(stopMinutes)}, so this step was stopped.",
                            Outcome = AgentOutcome.Failed,
                            EndingState = RunStepState.Interrupted,
                        },
                        PairStop.Silence);
                }

                return new PairedReview(read, null, PairStop.None);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                return new PairedReview(null, null, PairStop.Stopping);
            }
            catch (Exception) when (watch.Stopped)
            {
                return new PairedReview(
                    null,
                    new AgentStepResult
                    {
                        Succeeded = false,
                        Detail = $"No word from the agent for {SilenceWatchLoop.Minutes(stopMinutes)}, so this step was stopped.",
                        Outcome = AgentOutcome.Failed,
                        EndingState = RunStepState.Interrupted,
                    },
                    PairStop.Silence);
            }
            catch (Exception) when (live.PersonCancelled(attempt.Token, stopping))
            {
                return new PairedReview(null, null, PairStop.Cancelled);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Run {RunId} failed during {Step}", runId, run.Steps[position].Name);

                return new PairedReview(
                    null,
                    new AgentStepResult
                    {
                        Succeeded = false,
                        Detail = $"The {RunCoordinator.Name(run.Steps[position])} step could not be run: {ex.Message}",
                        Outcome = AgentOutcome.Failed,
                    },
                    PairStop.Failed);
            }
            finally
            {
                await until.CancelAsync();
                await watching;
            }
        }

        var firstTask = runFirst ? RunOneAsync(first) : Task.FromResult<PairedReview?>(null);
        var secondTask = runSecond ? RunOneAsync(second) : Task.FromResult<PairedReview?>(null);

        var sides = await Task.WhenAll(firstTask, secondTask);
        var firstSide = sides[0];
        var secondSide = sides[1];

        if (live.PersonCancelled(attempt.Token, stopping)
            || firstSide?.Stop == PairStop.Cancelled
            || secondSide?.Stop == PairStop.Cancelled)
        {
            return null;
        }

        if (firstSide?.Stop == PairStop.Stopping || secondSide?.Stop == PairStop.Stopping)
        {
            var interrupted = new List<StepMoveWrite>();

            if (runFirst)
            {
                interrupted.Add(new StepMoveWrite
                {
                    Position = first,
                    Event = StepEvent.Interrupt,
                    Detail = "The application stopped before the step finished.",
                });
            }

            if (runSecond)
            {
                interrupted.Add(new StepMoveWrite
                {
                    Position = second,
                    Event = StepEvent.Interrupt,
                    Detail = "The application stopped before the step finished.",
                });
            }

            if (stepMoves.MovingAll(runId, interrupted) is not null)
            {
                // Both endings are already written, so only the transcript is closed: a machine
                // switching off is not the run failing, and the board and the judge are not told.
                await stepStopping.SettlePairAsync(
                    runId,
                    first,
                    StepEvent.Interrupt,
                    "The application stopped before the step finished.",
                    stopping,
                    judgeFailure: false);
            }

            return null;
        }

        var reads = new List<(int Position, ReviewRead Read)>();

        if (runFirst)
        {
            reads.Add((first, firstSide?.Read ?? new ReviewRead(null, firstSide?.Ending)));
        }

        if (runSecond)
        {
            reads.Add((second, secondSide?.Read ?? new ReviewRead(null, secondSide?.Ending)));
        }

        var results = new Dictionary<int, AgentStepResult>();

        if (!runFirst)
        {
            results[first] = ReviewRoundEnding.Stored(run.Steps[first]);
        }

        if (!runSecond)
        {
            results[second] = ReviewRoundEnding.Stored(run.Steps[second]);
        }

        var sealedCleanly = true;

        try
        {
            foreach (var (position, result) in await reviewRounds.SealAsync(run, reads, brief, stopping))
            {
                results[position] = result;
            }
        }
        catch (Exception ex) when (!stopping.IsCancellationRequested && !live.PersonCancelled(attempt.Token, stopping))
        {
            // A seal that throws leaves its reviewer without an ending; both are still written in
            // one move below, so the run stops somewhere a person can retry it.
            logger.LogError(ex, "Run {RunId} could not seal its reviewers' endings", runId);

            sealedCleanly = false;

            foreach (var position in new[] { first, second })
            {
                results.TryAdd(position, new AgentStepResult
                {
                    Succeeded = false,
                    Detail = $"The round's reviewers could not be sealed: {ex.Message}",
                    Outcome = AgentOutcome.Failed,
                });
            }
        }

        var firstResult = results[first];
        var secondResult = results[second];

        // The round's stray files are one commit of its own, once both have ended, made after both
        // words files so neither seal can sweep them in (ADR-013 §5).
        var sealedDrafts = reads
            .Select(entry => entry.Read.Draft)
            .OfType<ReviewDraft>()
            .ToList();

        if (sealedCleanly && sealedDrafts.Count > 0)
        {
            var framed = ReviewRoundEnding.Recorded(
                ReviewRoundEnding.Recorded(run, first, firstResult), second, secondResult);

            var later = sealedDrafts[^1];
            RoundLeftovers? leftovers = null;

            try
            {
                leftovers = await reviewRounds.CommitStrayAsync(
                    framed,
                    later.Position,
                    framed.Steps[later.Position],
                    later.StepBase,
                    later.Directory,
                    brief,
                    later.Description,
                    stopping);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Both endings are still written below, so a leftover commit that throws names
                // nothing and leaves a run a person can retry rather than one stuck running.
                logger.LogWarning(ex, "Run {RunId} could not commit what its reviewers left", runId);
            }

            if (leftovers is { } committed)
            {
                // The round's leftovers belong to its later reviewer whichever reviewer sealed
                // last, so a retry that re-runs only the earlier one is still named as a change no
                // later review saw (ADR-013 §5, §10).
                secondResult = secondResult with
                {
                    Commit = committed.Commit,
                    Held = committed.Held,
                    FilesCommittedApart = committed.Files,
                };

                results[second] = secondResult;
            }
        }

        var bothSucceeded = firstResult.Succeeded && secondResult.Succeeded;

        var decision = bothSucceeded
            ? LoopRules.AfterStepEnded(
                ReviewRoundEnding.Recorded(run, first, firstResult), second, secondResult)
            : LoopDecision.NothingToDo;

        var moves = new List<StepMoveWrite>();

        if (runFirst)
        {
            moves.Add(new StepMoveWrite
            {
                Position = first,
                Event = EventOf(firstResult, decision, isSecond: false, firstSide?.Stop),
                Detail = DetailOf(firstResult, decision, isSecond: false, power.Read().SleptSince(asleep)),
            });
        }

        if (runSecond)
        {
            moves.Add(new StepMoveWrite
            {
                Position = second,
                Event = EventOf(secondResult, decision, isSecond: true, secondSide?.Stop),
                Detail = DetailOf(secondResult, decision, isSecond: true, power.Read().SleptSince(asleep)),
            });
        }

        var costs = sealedDrafts
            .Select(draft => draft.Cost)
            .OfType<StepCost>()
            .ToList();

        if (live.PersonCancelled(attempt.Token, stopping))
        {
            // The seals are already on the branch but the endings are not recorded; the cancel
            // records both reviewers from the run as it stands.
            return null;
        }

        // A refused or unfitting write leaves both reviewers running, so their endings are written
        // without the loop's change and the run is stopped where a person can act on it (#194, #268).
        async Task StopWithoutTheChangeAsync(string failedDetail)
        {
            // The reviewer that did not succeed is the one the run is stopped at, so a Retry re-runs
            // only it. When both succeeded and only the write failed, the later one is stopped at.
            var blocking = moves
                .Select(move => move.Position)
                .Where(position => !results[position].Succeeded)
                .DefaultIfEmpty(moves[^1].Position)
                .First();

            AgentStepResult Blocked(AgentStepResult result, int position) => position == blocking
                ? result with
                {
                    Succeeded = false,
                    Detail = failedDetail,
                    Outcome = AgentOutcome.Failed,
                    EndingState = null,
                }
                : result;

            var firstEnding = Blocked(firstResult, first);
            var secondEnding = Blocked(secondResult, second);

            var stopped = stepMoves.MovingAll(
                runId,
                moves
                    .Select(move => move.Position == blocking
                        ? move with { Event = StepEvent.Fail, Detail = failedDetail }
                        : move with { Detail = DetailOf(firstResult, decision, isSecond: false, power.Read().SleptSince(asleep)) })
                    .ToList(),
                otherChanges: recorded =>
                {
                    var withEndings = ReviewRoundEnding.Recorded(
                        ReviewRoundEnding.Recorded(recorded, first, firstEnding, keepDetail: true),
                        second,
                        secondEnding,
                        keepDetail: true);

                    return decision.LeftNitsAtCutoff
                        ? withEndings.WithStep(second, step => step with { EndedAtNitCutoff = true })
                        : withEndings;
                },
                costs: costs);

            if (stopped is not null)
            {
                await stepStopping.SettlePairAsync(runId, blocking, StepEvent.Fail, failedDetail, stopping);
            }
        }

        Run? walked;

        try
        {
            walked = stepMoves.MovingAll(
                runId,
                moves,
                otherChanges: recorded =>
                {
                    var withEndings = ReviewRoundEnding.Recorded(
                        ReviewRoundEnding.Recorded(recorded, first, firstResult, keepDetail: true),
                        second,
                        secondResult,
                        keepDetail: true);

                    if (decision.LeftNitsAtCutoff)
                    {
                        withEndings = withEndings.WithStep(second, step => step with { EndedAtNitCutoff = true });
                    }

                    if (decision.Change is not { } change)
                    {
                        return withEndings;
                    }

                    var applied = withEndings.Applying(change);

                    return decision.ReviewerQuestions is { Count: > 0 } questions
                        ? applied.WithStep(
                            change.InsertAfterPosition + 1,
                            added => added with { Concerns = LoopRules.ConcernsOfQuestions(added.Id, questions) })
                        : applied;
                },
                costs: costs);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogError(
                ex, "Run {RunId} could not write its reviewers' endings with their loop's change", runId);

            var slept = power.Read().SleptSince(asleep);

            await StopWithoutTheChangeAsync(
                $"{secondResult.Detail} The run's list changed while it worked, so what follows "
                + "could not be written." + StepStopping.SleepClause(slept));

            return null;
        }

        if (walked is null)
        {
            await StopWithoutTheChangeAsync(
                $"{secondResult.Detail} The run's reviewers' endings could not be written, so the "
                + "run was stopped here." + StepStopping.SleepClause(power.Read().SleptSince(asleep)));

            return null;
        }

        if (decision.Change is not null)
        {
            loopLog.LogAfterStep(runId, walked.Steps[second], decision);
        }

        if (!bothSucceeded)
        {
            var blocking = firstResult.Succeeded ? second : first;
            var blockingEvent = blocking == first
                ? EventOf(firstResult, decision, false, firstSide?.Stop)
                : EventOf(secondResult, decision, true, secondSide?.Stop);

            await stepStopping.SettlePairAsync(
                runId, blocking, blockingEvent, walked.Steps[blocking].Detail ?? "", stopping);

            return null;
        }

        var upkeepLimit = runOptions.CurrentValue.AfterStepLimit;

        using (var upkeepTimed = new CancellationTokenSource(TimeSpan.FromMinutes(upkeepLimit), time))
        using (var upkeep = CancellationTokenSource.CreateLinkedTokenSource(stopping, upkeepTimed.Token))
        {
            try
            {
                await draftPullRequests.KeepPullRequestCurrentAsync(runId, second, upkeep.Token, card);

                if (upkeepTimed.IsCancellationRequested && !stopping.IsCancellationRequested)
                {
                    logger.LogWarning(
                        "Run {RunId} ran out of time keeping its pull request current after {Step}",
                        runId,
                        walked.Steps[second].Name);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The reviewers' endings are already written, so a draft that cannot be refreshed
                // is named and the round still ends where it should.
                logger.LogWarning(
                    ex, "Run {RunId} could not keep its pull request current after {Step}",
                    runId, walked.Steps[second].Name);
            }
        }

        bool endedAtAPause;

        try
        {
            endedAtAPause = await roundEnding.EndAsync(
                runId,
                new RoundEnd
                {
                    FollowedPosition = second,
                    Ended = walked,
                    Decision = decision,
                    Round = decision.Loop is { } loop ? new JudgeRound(loop, walked.Steps[second].Round) : null,
                    EndsARound = LoopRules.EndsARound(walked, second),
                    JudgeRuns = !(decision.Change is null && second + 1 == walked.Steps.Count - 1),
                    Held = null,
                },
                attempt,
                card,
                stopping);
        }
        catch (OperationCanceledException) when (
            live.PersonCancelled(attempt.Token, stopping) || stopping.IsCancellationRequested)
        {
            return null;
        }

        if (endedAtAPause || decision.Outcome == LoopOutcome.AskThePerson)
        {
            return null;
        }

        return (walked, second + 1);
    }

    private static StepEvent EventOf(
        AgentStepResult result, LoopDecision decision, bool isSecond, PairStop? stop)
    {
        if (result.Succeeded)
        {
            return isSecond && decision.EndsAsFixRequested ? StepEvent.RequestFix : StepEvent.Finish;
        }

        return stop == PairStop.Silence || result.EndingState == RunStepState.Interrupted
            ? StepEvent.Interrupt
            : result.Outcome == AgentOutcome.OutOfAllowance
                ? StepEvent.RunOutOfAllowance
                : StepEvent.Fail;
    }

    private static string DetailOf(
        AgentStepResult result, LoopDecision decision, bool isSecond, TimeSpan asleep)
    {
        var sentence = isSecond && decision.SentenceAdded is { } added
            ? $"{result.Detail} {added}"
            : result.Detail;

        return sentence + StepStopping.SleepClause(asleep);
    }

    /// <summary>
    /// Has the conflict judge read a person's answer of Continue with feedback to a pause with
    /// questions, and asks again the questions it found open, directly after the answered pause.
    /// Returns whether a reading was started.
    /// </summary>
    /// <remarks>
    /// A reading that fails, goes silent or is cut off asks nothing: the judge never holds a run up
    /// (ADR-014 §6), and a Cancel writes nothing at all.
    /// </remarks>
    internal async Task<bool> ReadAnswerAsync(
        string runId, int position, bool heldPauseAdded, LiveAttempt attempt, CancellationToken stopping)
    {
        if (runs.Find(runId) is not { Judge: not null } run
            || position >= run.Steps.Count
            || run.Steps[position] is not { Decision: DecideAnswer.ContinueWithFeedback } answered
            || LoopRules.QuestionsOf(answered).Count == 0)
        {
            return false;
        }

        var reading = await judge.ReadAnswerAsync(runId, position, attempt.Token);

        if (live.PersonCancelled(attempt.Token, stopping) || !reading.Read || reading.StillOpen.Count == 0)
        {
            return true;
        }

        try
        {
            judgePauses.AfterAnswer(runId, position, reading.StillOpen, heldPauseAdded);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not ask again what the answer at {Step} left open", runId, answered.Name);
        }

        return true;
    }
}
