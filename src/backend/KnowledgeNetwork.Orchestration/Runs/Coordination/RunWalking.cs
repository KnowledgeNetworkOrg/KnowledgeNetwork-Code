using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepMoves;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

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
    IConflictJudge? judge,
    ILogger<RunWalking> logger,
    JudgePauses? judgePauses = null,
    ILockedFilesGuard? lockedFiles = null)
{
    /// <summary>Read through <see cref="PassesUnderWay"/>.</summary>
    private int _passes;

    internal int PassesUnderWay => Volatile.Read(ref _passes);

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
        Interlocked.Increment(ref _passes);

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
                Interlocked.Decrement(ref _passes);

                live.SettleIfEnded(runId, attempt);

                offerRoom();
            }
        });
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

        await RunStepsAsync(runId, from, brief, attempt, stopping);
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

            var watch = new SilenceWatch(noteMinutes, stopMinutes, events.Published(runId), power.Read());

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
                            result.HadNoProgress);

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
                        findings: result.Findings, flag: result.Flag, hadNoProgress: result.HadNoProgress),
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

            // The judge looks after the round's one write and before anything follows it, a decision
            // the round added included. When the round changed nothing and Land is next, the
            // BeforeLand session is the round's, so it does not run twice with only the trial
            // between; the pause for a held file is still written here.
            JudgePause? pause = null;

            if (LoopRules.EndsARound(ended, position))
            {
                IReadOnlyList<JudgeQuestion> asked = [];
                var judgeRunsHere = judge is not null
                    && run.Judge is not null
                    && !(decision.Change is null && position + 1 == ended.Steps.Count - 1);

                if (judgeRunsHere)
                {
                    try
                    {
                        asked = await judge!.RunAsync(
                            runId,
                            JudgeMoment.AfterRound,
                            position,
                            decision.Loop is { } loop ? new JudgeRound(loop, step.Round) : null,
                            attempt.Token);
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Run {RunId} could not run its conflict judge after {Step}", runId, step.Name);
                    }
                }

                var held = await HeldFilesAtAsync(ended, card, attempt);

                if (judgePauses is not null)
                {
                    pause = judgePauses.AfterRound(runId, ended, position, decision, asked, held);
                }
            }

            // A question is reached only once the pull request shows why the run stopped, and a
            // question beside a round's own decision updates the pull request a second time.
            if (pause is not null)
            {
                await draftPullRequests.KeepPullRequestCurrentAsync(runId, pause.Position, stopping, card);

                runs.Update(runId, current => current.Waiting(pause.Position, time.GetUtcNow()));

                return;
            }

            // A decision is reached only once the pull request shows why the run stopped, so a person
            // cannot answer it while the update is still running (#194).
            if (decision.Change is { AddsADecision: true } reached)
            {
                runs.Update(runId, current => current.Waiting(reached.InsertAfterPosition + 1, time.GetUtcNow()));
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
        if (judge is null
            || judgePauses is null
            || runs.Find(runId) is not { Judge: not null } run
            || position >= run.Steps.Count
            || run.Steps[position] is not { Decision: DecideAnswer.ContinueWithFeedback } answered
            || LoopRules.QuestionsOf(answered).Count == 0)
        {
            return false;
        }

        var reading = AnswerReading.NotRead;

        try
        {
            reading = await judge.ReadAnswerAsync(runId, position, attempt.Token);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not read the answer at {Step}", runId, answered.Name);
        }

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

    /// <summary>
    /// The locked files still unanswered, with whether an earlier Allow no longer applies. A git
    /// failure is logged here and gathered again at the next moment: only Land's own check stops
    /// the run on one. A file whose allowed version cannot be read is still asked, as Land asks it.
    /// </summary>
    private async Task<IReadOnlyList<HeldFileFact>> HeldFilesAtAsync(Run run, string card, LiveAttempt attempt)
    {
        if (lockedFiles is null || run.Directory is not { Length: > 0 } directory)
        {
            return [];
        }

        IReadOnlyList<string> files;

        try
        {
            files = await lockedFiles.UnallowedAsync(directory, run, card, attempt.Token);
        }
        catch (OperationCanceledException) when (attempt.Token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not gather its locked files for a pause", run.Id);

            return [];
        }

        var held = new List<HeldFileFact>();

        foreach (var file in files)
        {
            try
            {
                var allowed = await lockedFiles.AllowedVersionAsync(directory, run, file, attempt.Token);

                held.Add(new HeldFileFact(file, allowed.EarlierAllowNoLongerApplies));
            }
            catch (GitCommandException ex)
            {
                logger.LogWarning(ex, "Run {RunId} could not read the allowed version of {Path}", run.Id, file);

                held.Add(new HeldFileFact(file, false));
            }
        }

        return held;
    }
}
