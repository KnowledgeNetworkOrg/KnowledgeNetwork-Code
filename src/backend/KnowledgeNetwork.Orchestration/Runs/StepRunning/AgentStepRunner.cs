using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Runs.StepRunning;

/// <summary>Performs one agent step of kind plan, edit, check or review.</summary>
public interface IAgentStepRunner
{
    /// <param name="position">
    /// Where the step sits in the run, counted from 0. The step is read from there, and its
    /// <em>job</em> chooses the prompt; its events and commit are labelled with the position,
    /// because two steps can share a name.
    /// </param>
    /// <param name="cancellationToken">Ends the agent: a person's cancel or the application stopping.</param>
    /// <param name="stoppingToken">
    /// The only token the step's commit and push see, besides the after-step limit
    /// (<see cref="RunOptions.AfterStepLimitMinutes"/>). A git process cut off part-way keeps running
    /// and holds the index lock, so a cancel lets the step finish recording.
    /// </param>
    Task<AgentStepResult> RunAsync(
        Run run,
        int position,
        TaskBrief brief,
        CancellationToken cancellationToken = default,
        CancellationToken stoppingToken = default);

    /// <summary>
    /// Records a cancel at a step: commits whatever the agent left in the working copy, with the
    /// step marked cancelled, and pushes it.
    /// </summary>
    /// <remarks>
    /// Called once the agent's process is gone and before the run's row records the cancel.
    /// Nothing an attempt did is thrown away (<c>ADR-003-steps-pushed-and-runs-resumed.md</c>), so
    /// a later retry starts from this commit. <b>Never throws</b> for a commit or a push that
    /// failed: those are logged, and a cancel is a cancel whether or not its commit could be
    /// written.
    /// </remarks>
    /// <returns>The commit, or null when there was no working copy or it could not be written.</returns>
    Task<string?> RecordCancelAsync(Run run, int position, CancellationToken cancellationToken = default);
}

/// <summary>
/// Runs an agent against a card and records what it did as a commit.
/// </summary>
/// <remarks>
/// The agent's kinds of step differ in two things only: the prompt they send, and what they do with
/// the working copy afterwards. This class runs the step, writes its commits, and calls the classes
/// beside it that each do one job: what the agent is told (<see cref="StepInstructions"/>), judging
/// its reply (<see cref="ReplyJudge"/>) and the board's sentence about it (<see cref="StepSentence"/>),
/// following the agent while it works (<see cref="AgentWatch"/>), and recording what the step cost
/// (<see cref="StepCostRecording"/>).
/// </remarks>
public sealed class AgentStepRunner(
    IAgentHarnessRegistry agents,
    IStepCommits commits,
    IRunRecordFile record,
    IRunEventHub events,
    ILogger<AgentStepRunner> logger,
    ILoggerFactory loggerFactory,
    ResolveStep resolveStep,
    IStepCosts? costs = null,
    IOptions<DiagnosticsOptions>? diagnostics = null,
    ILockedFilesGuard? lockedFiles = null,
    IOptionsMonitor<RunOptions>? runOptions = null,
    TimeProvider? time = null,
    ButtonServer? buttons = null) : IAgentStepRunner
{
    /// <summary>Far shorter than the first run's limit: the work is done, and only a press is missing.</summary>
    internal static readonly TimeSpan AskAgainLimit = TimeSpan.FromMinutes(10);

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private readonly StepInstructions instructions = new(commits, loggerFactory.CreateLogger<StepInstructions>());

    private readonly AgentWatch watch = new(events, loggerFactory.CreateLogger<AgentWatch>());

    private readonly StepCostRecording costRecording = new(costs, loggerFactory.CreateLogger<StepCostRecording>(), time);

    public async Task<AgentStepResult> RunAsync(
        Run run,
        int position,
        TaskBrief brief,
        CancellationToken cancellationToken = default,
        CancellationToken stoppingToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(position, run.Steps.Count);

        if (run.Directory is null)
        {
            return new AgentStepResult
            {
                Succeeded = false,
                Detail = "There is no working copy to run in.",
                Outcome = AgentOutcome.CouldNotRun,
            };
        }

        var assignment = StepAssignment.Of(run, position);

        if (assignment.Role == StepRole.Resolve)
        {
            return await resolveStep.RunAsync(
                run,
                position,
                (conflicted, beforeCommit) => RunOrdinaryAsync(
                    run, position, brief, assignment, conflicted, beforeCommit, cancellationToken, stoppingToken),
                cancellationToken,
                stoppingToken);
        }

        return await RunOrdinaryAsync(
            run, position, brief, assignment, null, null, cancellationToken, stoppingToken);
    }

    private async Task<AgentStepResult> RunOrdinaryAsync(
        Run run,
        int position,
        TaskBrief brief,
        StepAssignment assignment,
        IReadOnlyList<string>? conflicted,
        ResolveStep.BeforeCommitAsync? beforeCommit,
        CancellationToken cancellationToken,
        CancellationToken stoppingToken)
    {
        var step = run.Steps[position];
        var agent = agents.Get(step.Agent ?? run.Agent);
        var directory = run.Directory!;
        var stepBase = await commits.HeadAsync(directory, cancellationToken);

        // A repeat review is one the review loop inserted, so it has an earlier review in its own
        // thread to repeat. A workflow Review starts a thread of its own (ADR-008, addendum of
        // 2026-09-30), so whatever it marks with (again) has nothing before it in that thread.
        var reviewBefore = step.Origin == RunStepOrigin.ReviewLoop;

        WatchedAgent watched;

        // This step's buttons, open only while the agent works, and the last valid press read off
        // them before they are closed. Opened after the nothing-to-answer guard so a step that
        // fails without running never offers a button (ADR-010 §2, §7).
        StepButtons? opened = null;
        string? buttonsAddress = null;
        ReviewVerdict? pressed = null;
        CheckVerdict? checkPressed = null;
        string? checkLine = null;
        StepFindings? findingsPressed = null;

        // Released on every way out of this block, before FinishAsync writes the step's record
        // and commit, so neither commit sees the partner's words file as removed.
        ReviewerIsolation? isolation;

        try
        {
            isolation = await ReviewerIsolation.BeginAsync(
                run, position, directory, record, logger, cancellationToken, commits);
        }
        catch (Exception ex) when (DiskErrors.Includes(ex))
        {
            logger.LogWarning(ex, "Run {RunId} could not set its {Step} step apart from its partner's words", run.Id, step.Name);

            return new AgentStepResult
            {
                Succeeded = false,
                Detail = "The other reviewer's words could not be moved out of the working copy, so the review did not run.",
                Outcome = AgentOutcome.CouldNotRun,
            };
        }

        try
        {
            await using (isolation)
            {
                var (prompt, nothingToAnswer) = await instructions.PromptAsync(
                    run, position, brief, directory, assignment, cancellationToken, conflicted);

                // A fix exists to answer a review or a check, so one that left no words leaves it nothing
                // to do. Sending the agent anyway would make a step that cannot be judged: it has nothing
                // to fix, and "changed nothing" would read as success while every finding stands. The run
                // stops here instead, with a sentence saying why, and a person decides what happens next.
                // Since #196 a Review or Check that loses its words fails itself, so this is only a guard.
                if (nothingToAnswer)
                {
                    var answered = assignment.Role == StepRole.FixCheck ? "check" : "review";

                    return new AgentStepResult
                    {
                        Succeeded = false,
                        Detail = $"The {answered} this step answers left no words, so there was nothing to fix."
                            + " This step did not run.",
                        Outcome = AgentOutcome.CouldNotRun,
                    };
                }

                var buttonSet = ButtonsFor(assignment);

                if (buttonSet is { } set)
                {
                    if (buttons?.EngineAddress is null)
                    {
                        return new AgentStepResult
                        {
                            Succeeded = false,
                            Detail = set switch
                            {
                                ButtonSet.Fix => "The fix's finding buttons could not be offered, so the fix did not run.",
                                ButtonSet.Check => "The check's buttons could not be offered, so the check did not run.",
                                _ => "The review's verdict button could not be offered, so the review did not run.",
                            },
                            Outcome = AgentOutcome.CouldNotRun,
                        };
                    }

                    var handed = set is ButtonSet.Review or ButtonSet.Fix or ButtonSet.Check
                        ? FindingsLedger.ForStep(run, position)
                        : null;

                    opened = buttons.Open(run.Id, step.Id, set, handed);
                    buttonsAddress = opened.Address;
                }

                // The extra ask for a missing answer runs here too, so the same buttons stay open and a
                // reviewer's partner stays set apart until both runs are over.
                try
                {
                    watched = await WatchAndAskAgainAsync(
                        agent, run, position, step, directory, prompt, opened, buttonsAddress, cancellationToken);
                }
                finally
                {
                    if (opened is not null)
                    {
                        logger.LogInformation(
                            "Run {RunId} step {StepId}: {Presses} presses, verdict {Verdict}, check {Check}",
                            run.Id, step.Id, opened.Presses, opened.Verdict, opened.CheckVerdict);
                        pressed = opened.Verdict;
                        checkPressed = opened.CheckVerdict;
                        checkLine = opened.CheckLine;
                        findingsPressed = opened.Set == ButtonSet.Verdict
                            ? null
                            : new StepFindings
                            {
                                Reports = opened.Reports,
                                Answers = opened.Answers,
                            };
                        opened.Dispose();

                        // A FAIL that named no failure is one unnamed failure, added here as a press of
                        // its own before anything reads the presses, so it is numbered and stored too.
                        if (step.Kind == RunStepKind.Check && findingsPressed is not null)
                        {
                            findingsPressed = ReplyJudge.WithUnnamedFailure(findingsPressed, checkPressed);
                        }
                    }
                }
            }
        }
        catch (GitCommandException ex) when (assignment.Role == StepRole.Resolve)
        {
            logger.LogWarning(ex, "Run {RunId} could not merge the base into its Resolve step", run.Id);

            return new AgentStepResult
            {
                Succeeded = false,
                Detail = ex.Explanation,
                Outcome = AgentOutcome.CouldNotRun,
            };
        }

        var limit = (runOptions?.CurrentValue ?? new RunOptions()).AfterStepLimit;

        using var timed = new CancellationTokenSource(TimeSpan.FromMinutes(limit), _time);
        using var after = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timed.Token);

        // Filled in once the agent is described, so a step cut off after that still records which
        // agent and model it ran with.
        StepRanWith? ranWithOnceKnown = null;

        try
        {
            return await FinishAsync();
        }
        catch (OperationCanceledException) when (timed.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("Run {RunId} ran out of time after its {Step} step", run.Id, step.Name);

            return new AgentStepResult
            {
                Succeeded = false,
                Detail = "The work after the agent finished ran out of time after "
                    + $"{RunOptions.AsMinutes(limit)}. Retry it to try again.",
                Outcome = AgentOutcome.Failed,
                SessionId = watched.SessionId,
                RanWith = ranWithOnceKnown,
            };
        }

        async Task<AgentStepResult> FinishAsync()
        {
            var afterToken = after.Token;

            // Asked for once and used twice: the commit's Agent trailer and the step's own record of what
            // it ran with say the same words.
            var description = await agent.DescribeAsync(afterToken);

            var ranWith = new StepRanWith
            {
                Program = description,
                Model = watched.Model ?? step.Model,
                Effort = step.Effort ?? agent.Effort,
            };

            ranWithOnceKnown = ranWith;

            // A step that failed, timed out or ran out of allowance still spent (#197).
            if (diagnostics?.Value.RecordRunActivity == true
                && costs is not null
                && watched.Outcome != AgentOutcome.CouldNotRun)
            {
                costRecording.RecordCost(run, position, step, ranWith, watched);
            }

            var touchedFiles = await commits.AnythingChangedAsync(directory, afterToken);

            // The step's own words, written after the question above and before the commit below:
            // written any earlier they would look like a change the agent made, and written any later
            // there would be no commit to carry them. The file is also staged with the commit, the way
            // the record is.
            var wordsFile = StepFiles.PathOf(run, step.Id, step with { RanWith = ranWith });

            var judged = ReplyJudge.Judge(
                assignment.Role,
                watched,
                touchedFiles,
                pressed,
                checkPressed,
                checkLine,
                findingsPressed?.Reports);

            // A Resolve's own check, asked where the merge is still in reach: it may fail the step,
            // and it must run before the words file and the record are written.
            if (beforeCommit is not null)
            {
                judged = await beforeCommit(watched, judged);
            }

            // The file carries the presses too, so the branch keeps the findings once the run's row
            // is gone (#213). It carries them under the rule the result below records them by, short of
            // the commit that seals the file, so a step whose presses do not count never commits IDs
            // its Retry would give again. They are numbered from the same run the ending is recorded
            // against, so the file and the store name each finding the same. Written after the
            // judgement, which reads the agent's reply, its presses and the question above, never this
            // file.
            var findingsCount = findingsPressed is not null
                && PressesCount(assignment.Role, watched, checkPressed, judged);

            var wroteWords = await StepFiles.WriteWordsAsync(
                directory,
                wordsFile,
                watched.Message,
                findingsCount ? RunEdits.NumberedFindings(run, position, step, findingsPressed!) : null,
                logger,
                run.Id,
                afterToken);

            // A Review or a Check hands its words to the next step, so losing the file fails it: the
            // failure is charged to the step that lost them, and an ordinary retry re-runs that step.
            var wordsLost = !wroteWords && step.Kind is RunStepKind.Review or RunStepKind.Check;

            var verdict = wordsLost ? judged with { Succeeded = false } : judged;

            // Only an agent that finished has a verdict: one that crashed or timed out after pressing
            // FAIL fails the run outright rather than going round the loop that owns the Check. A
            // Check whose words were lost has none either, so the loop does not send it round.
            var checkVerdict = !wordsLost && step.Kind == RunStepKind.Check && watched.Outcome == AgentOutcome.Succeeded
                ? checkPressed
                : null;

            // The run handed over carries this step already marked with its outcome, built here from
            // the verdict rather than read back from the store, so the page shows the step being
            // committed as succeeded, fix requested, failed, or interrupted when the allowance ran out,
            // rather than still running. Which ending is fix requested is the loop's to say (the check
            // loop's, or the Land loop's for its own Check), the same as when the coordinator moves the step.
            var outcome = verdict.Succeeded ? RunStepState.Succeeded
                : LoopRules.EndsAsFixRequested(step, checkVerdict) ? RunStepState.FixRequested
                : watched.Outcome == AgentOutcome.OutOfAllowance ? RunStepState.Interrupted
                : RunStepState.Failed;

            // The record is written after the question above and before the commit below, and the order
            // is not optional: written any earlier, the file would be a change in the working copy, and
            // the tool would believe the agent had edited something when it had not.
            var recordDetail = outcome is not (RunStepState.Succeeded or RunStepState.FixRequested)
                ? StepSentence.Explain(
                    step, watched, judged, checkVerdict, DiffSize.Nothing, commit: null,
                    assignment.Role, touchedFiles, pressed)
                    + (wordsLost
                        ? " Its words could not be written to its file, so no later step could read them."
                        : "")
                : null;

            await record.WriteAsync(
                Marked(run, position, outcome, ranWith, recordDetail, _time.GetUtcNow()),
                directory,
                afterToken);

            IReadOnlyList<string> held = verdict.StageEverything
                ? await HeldAsync(run, brief, directory, afterToken)
                : [];

            var commit = await RecordAsync(
                description, run, position, step, stepBase, watched, verdict, checkVerdict, wordsFile, directory, held, afterToken);

            // A Review or a Check was told only to read, so anything else it left behind is committed
            // apart rather than swept into the next step's commit (ADR-013 §5). The commit apart becomes
            // this step's recorded commit, which still names the held files.
            IReadOnlyList<string> filesCommittedApart = [];

            if (commit is not null && step.Kind is RunStepKind.Review or RunStepKind.Check)
            {
                (commit, held, filesCommittedApart) = await CommitApartAsync(
                    run, position, step, stepBase, directory, brief, watched, verdict, description,
                    commit, held, afterToken);
            }

            // A lost commit leaves a Review's or a Check's words nowhere the next step can read them,
            // and nothing is committed, so there is nothing on the branch to correct.
            var unsealed = commit is null && step.Kind is RunStepKind.Review or RunStepKind.Check;
            var succeeded = verdict.Succeeded && !unsealed;

            // The push happens whether the step succeeded or failed, so the branch on GitHub is never
            // more than one step behind the working copy. A step whose commit could not be written has
            // nothing to push, and a push that fails does not fail the step — it is only logged, inside
            // the push method itself, and the next push carries what this one could not. A held commit
            // is pushed like any other: Land is the gate that keeps it out of the person's code.
            if (commit is not null && run.Branch is { Length: > 0 } branch)
            {
                await commits.PushAsync(directory, branch, afterToken);
            }

            var size = commit is null
                ? DiffSize.Nothing
                : await commits.MeasureAsync(directory, stepBase, commit, afterToken);

            var detail = StepSentence.Explain(
                step, watched, judged, checkVerdict, size, commit, assignment.Role, touchedFiles, pressed);

            // The words file is the handover, so losing it is part of what happened rather than only a
            // log line: the board's sentence is the one place a person looks mid-run.
            if (wordsLost)
            {
                detail += " Its words could not be written to its file, so no later step could read them.";
            }
            else if (unsealed)
            {
                detail += " Its words could not be sealed by a commit, so no later step could read them.";
            }
            else if (!wroteWords)
            {
                detail += " Its words could not be written to its file.";
            }

            if (commit is null)
            {
                held = [];
            }

            return new AgentStepResult
            {
                Succeeded = succeeded,
                Held = held,
                FilesCommittedApart = filesCommittedApart,
                Detail = detail,
                Commit = commit,
                SessionId = watched.SessionId,
                RanWith = ranWith,
                Outcome = watched.Outcome,
                Verdict = step.Kind == RunStepKind.Review && succeeded ? pressed : null,
                CheckVerdict = unsealed ? null : checkVerdict,
                // The words file is written and the commit made by now, so these are the two facts
                // the findings rule could not know when it decided what the file carries.
                Findings = PressesCount(assignment.Role, watched, checkPressed, judged)
                    && !wordsLost
                    && commit is not null
                    ? findingsPressed
                    : null,
                Flag = assignment.Role is StepRole.Review or StepRole.SecondReview or StepRole.FixReview
                    && succeeded
                    ? ReplyJudge.FlagOf(watched.Message)
                    : null,
                HadNoProgress = step.Kind == RunStepKind.Review && succeeded && reviewBefore
                    && ReplyJudge.NoProgressIn(watched.Message),
            };
        }
    }

    /// <summary>
    /// Runs the agent, and asks it once more in the same session when a Check or a Review finished
    /// without pressing its answer (ADR-010, addendum of 2026-10-23).
    /// </summary>
    /// <remarks>
    /// Best effort: the ask only saves a step that did its work and forgot the last press, so any
    /// other ending, and a second launch that cannot start, leave the first run's result as it was.
    /// Only a press is read as the answer, never the words of either run.
    /// </remarks>
    private async Task<WatchedAgent> WatchAndAskAgainAsync(
        IAgentHarness agent,
        Run run,
        int position,
        RunStep step,
        string directory,
        string prompt,
        StepButtons? opened,
        string? buttonsAddress,
        CancellationToken cancellationToken)
    {
        var first = await watch.WatchAsync(
            agent, run.Id, position, step.Name, directory, prompt, step.Model, step.Effort, buttonsAddress, cancellationToken);

        if (opened is null
            || step.Kind is not (RunStepKind.Check or RunStepKind.Review)
            || first.Outcome != AgentOutcome.Succeeded
            || cancellationToken.IsCancellationRequested
            || first.SessionId is not { Length: > 0 } session
            || Answered(step, opened))
        {
            return first;
        }

        var model = first.Model ?? step.Model;

        logger.LogInformation(
            "Run {RunId} step {StepId} ({Model}) ended without pressing its answer; asking once more in session {Session}",
            run.Id, step.Id, model, session);

        var ask = await watch.WatchAsync(
            agent,
            run.Id,
            position,
            step.Name,
            directory,
            AgentPrompts.AnswerMissing(step.Kind, opened.Set != ButtonSet.Verdict),
            step.Model,
            step.Effort,
            buttonsAddress,
            cancellationToken,
            resumeSessionId: session,
            timeout: AskAgainLimit);

        if (ask.Outcome == AgentOutcome.CouldNotRun)
        {
            logger.LogInformation(
                "Run {RunId} step {StepId} ({Model}): the second ask could not be started, so the step ends as it would have",
                run.Id, step.Id, model);

            return first;
        }

        logger.LogInformation(
            "Run {RunId} step {StepId} ({Model}): the second ask {Result}",
            run.Id,
            step.Id,
            model,
            ask.Outcome == AgentOutcome.Succeeded && Answered(step, opened)
                ? "was answered"
                : $"was not answered ({ask.Outcome})");

        return first.ThenAsked(ask);
    }

    /// <summary>Whether the step's own answer has been pressed: findings alone are not the answer.</summary>
    private static bool Answered(RunStep step, StepButtons opened) =>
        step.Kind == RunStepKind.Check ? opened.CheckVerdict is not null : opened.Verdict is not null;

    /// <summary>
    /// The run as it stands the instant before its commit is written: this step ended, with the
    /// outcome the verdict gave it, or fix requested when it is a Check the loop will send round.
    /// </summary>
    /// <remarks>
    /// Without the commit, which is the one about to carry this very file. Only a step that ends the
    /// run gets its sentence here, built without the commit; any other step's comes from the next
    /// step's rebuild.
    /// </remarks>
    private static Run Marked(
        Run run,
        int position,
        RunStepState outcome,
        StepRanWith ranWith,
        string? detail,
        DateTimeOffset now) =>
        run.WithStep(position, step => step with
        {
            State = outcome,
            FinishedAt = now,
            RanWith = ranWith,
            Detail = detail ?? step.Detail,
        });

    /// <summary>
    /// The buttons a job offers while the agent works. A step whose buttons could not be offered
    /// does not run, so a job with none is never told to press one.
    /// </summary>
#pragma warning disable CS8524 // An unnamed role cannot reach here, but a new named one must be a warning.
    private static ButtonSet? ButtonsFor(StepAssignment assignment) => assignment.Role switch
    {
        StepRole.Plan => null,
        StepRole.Change => null,
        StepRole.FixReview => assignment.OwnedByReviewLoop ? ButtonSet.Fix : null,
        StepRole.FixCheck => ButtonSet.Fix,
        StepRole.Resolve => null,
        StepRole.Check => ButtonSet.Check,
        StepRole.Review => assignment.OwnedByReviewLoop ? ButtonSet.Review : ButtonSet.Verdict,
        StepRole.SecondReview => assignment.OwnedByReviewLoop ? ButtonSet.Review : ButtonSet.Verdict,
    };
#pragma warning restore CS8524

    /// <summary>
    /// Whether a step's finding presses count: it finished, and a Check pressed PASS or FAIL while
    /// any other job's judgement passed.
    /// </summary>
    private static bool PressesCount(
        StepRole role,
        WatchedAgent watched,
        CheckVerdict? checkPressed,
        StepJudgement judged) =>
        watched.Outcome == AgentOutcome.Succeeded
        && (role == StepRole.Check
            ? checkPressed is CheckVerdict.Pass or CheckVerdict.Fail
            : judged.Succeeded);

    /// <summary>
    /// The locked files about to be committed, or none when the repository locks nothing.
    /// </summary>
    /// <remarks>
    /// A guard that cannot read the working copy holds nothing and says so in the log: the commit
    /// that follows asks git the same questions, and it fails the step if git is gone.
    /// </remarks>
    private async Task<IReadOnlyList<string>> HeldAsync(
        Run run,
        TaskBrief brief,
        string directory,
        CancellationToken cancellationToken)
    {
        if (lockedFiles is null)
        {
            return [];
        }

        try
        {
            return await lockedFiles.HeldAsync(directory, run, $"{brief.Title}\n{brief.Body}", cancellationToken);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not check its change against the locked files", run.Id);

            return [];
        }
    }

    private async Task<string?> RecordAsync(
        string description,
        Run run,
        int position,
        RunStep step,
        string stepBase,
        WatchedAgent watched,
        StepJudgement verdict,
        CheckVerdict? checkVerdict,
        string wordsFile,
        string directory,
        IReadOnlyList<string> held,
        CancellationToken cancellationToken)
    {
        var name = step.Name.ToLowerInvariant();

        // A run that spent the account's allowance is interrupted, not failed (#197): its commit
        // says so in its subject and its outcome trailer, exactly as a cancel says cancelled.
        var ranOutOfAllowance = watched.Outcome == AgentOutcome.OutOfAllowance;

        try
        {
            return await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = ranOutOfAllowance
                        ? $"Interrupted {name} {Card(run)}"
                        : Subject(run, step.Kind, verdict.Succeeded, checkVerdict),
                    StageEverything = verdict.StageEverything,

                    // The step's words file as well as the record: the commit is the seal on both,
                    // and the file has to ride in it or it is not read back from anywhere.
                    AlsoStage = [record.PathOf(run), wordsFile],
                    Trailers = StepTrailers.For(
                        run,
                        name,
                        step.Id,
                        position,
                        stepBase,
                        ranOutOfAllowance ? StepOutcome.Interrupted
                            : verdict.Succeeded ? StepOutcome.Succeeded : StepOutcome.Failed,
                        description,
                        watched.SessionId,
                        step.Attempt,
                        StepTrailers.CauseOf(step.Attempt),
                        held),
                },
                cancellationToken);
        }
        catch (GitCommandException ex)
        {
            // The step happened; only the record of it failed. Saying so is better than losing
            // both, and the working copy still holds whatever the agent did.
            logger.LogWarning(ex, "Run {RunId} could not commit its {Step} step", run.Id, name);

            return null;
        }
    }

    /// <summary>
    /// Commits whatever a Review or a Check left in the working copy besides its record and words,
    /// in a commit of its own right after the step's, and hands back that commit as the step's.
    /// </summary>
    /// <remarks>
    /// The stray files are the step's doing whether or not it claimed them, so they are named in a
    /// commit of their own rather than left for the next step to absorb. That commit carries the
    /// step's trailers and any locked files among them, so the pause asks about them and a Drop
    /// restores the version the person last allowed. A commit that cannot be written is logged and
    /// the step's own commit is kept, exactly as a lost step commit is today.
    /// </remarks>
    private async Task<(string Commit, IReadOnlyList<string> Held, IReadOnlyList<string> Files)> CommitApartAsync(
        Run run,
        int position,
        RunStep step,
        string stepBase,
        string directory,
        TaskBrief brief,
        WatchedAgent watched,
        StepJudgement verdict,
        string description,
        string commit,
        IReadOnlyList<string> held,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> stray;

        try
        {
            stray = await commits.ChangedPathsAsync(directory, cancellationToken);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not list what its {Step} step left behind", run.Id, step.Name);

            return (commit, held, Array.Empty<string>());
        }

        if (stray.Count == 0)
        {
            return (commit, held, Array.Empty<string>());
        }

        var name = step.Name.ToLowerInvariant();
        var left = await HeldAsync(run, brief, directory, cancellationToken);

        try
        {
            var apart = await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = $"Files left by the {name} {Card(run)}",
                    StageEverything = false,
                    AlsoStage = stray,
                    Trailers = StepTrailers.For(
                        run,
                        name,
                        step.Id,
                        position,
                        stepBase,
                        watched.Outcome == AgentOutcome.OutOfAllowance ? StepOutcome.Interrupted
                            : verdict.Succeeded ? StepOutcome.Succeeded : StepOutcome.Failed,
                        description,
                        watched.SessionId,
                        step.Attempt,
                        StepTrailers.CauseOf(step.Attempt),
                        left),
                },
                cancellationToken);

            return (apart, left, stray);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not commit what its {Step} step left behind", run.Id, name);

            return (commit, held, Array.Empty<string>());
        }
    }

    public async Task<string?> RecordCancelAsync(
        Run run,
        int position,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(position, run.Steps.Count);

        if (run.Directory is not { } directory)
        {
            return null;
        }

        var step = run.Steps[position];
        var name = step.Name.ToLowerInvariant();
        string commit;

        try
        {
            // A cancel can land while a Resolve's merge is open. Closing it first keeps the cancel
            // commit from concluding that merge, whatever the agent had done to the files.
            await resolveStep.CloseAsync(directory);

            var stepBase = await commits.HeadAsync(directory, cancellationToken);
            var description = await agents.Get(step.Agent ?? run.Agent).DescribeAsync(cancellationToken);

            // The step normally puts its partner's words back itself; this is for a stop that did
            // not let it, since the commit below stages everything and would record them as removed.
            await ReviewerIsolation.RestoreAsync(run, position, directory, commits, cancellationToken);

            // The record shows the run as the row is about to: this step cancelled and everything
            // after it waiting, drawn as skipped, so the branch and the board agree once the row
            // catches up.
            await record.WriteAsync(
                run.Cancelled(position, RunEdits.CancelledByAPerson, _time.GetUtcNow()),
                directory,
                cancellationToken);

            // Everything staged, whatever the kind: the agent was ended part-way, so what it left
            // is the attempt's only evidence. No words file and no session trailer, because an
            // agent that was killed never finished its reply.
            commit = await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = $"Cancelled {name} {Card(run)}",
                    Body = RunEdits.CancelledByAPerson,
                    StageEverything = true,
                    AlsoStage = [record.PathOf(run)],
                    Trailers = StepTrailers.For(
                        run,
                        name,
                        step.Id,
                        position,
                        stepBase,
                        StepOutcome.Cancelled,
                        description,
                        attempt: step.Attempt,
                        cause: StepTrailers.CauseOf(step.Attempt)),
                },
                cancellationToken);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not commit the cancel of its {Step} step", run.Id, name);

            return null;
        }

        // A push that fails is logged inside the push itself and changes nothing about the cancel.
        if (run.Branch is { Length: > 0 } branch)
        {
            await commits.PushAsync(directory, branch, cancellationToken);
        }

        return commit;
    }

    private static string Subject(Run run, RunStepKind kind, bool succeeded, CheckVerdict? checkVerdict)
    {
        var verb = kind switch
        {
            RunStepKind.Plan => succeeded ? "Plan" : "Failed to plan",
            RunStepKind.Edit => succeeded ? "Change" : "Failed to change",
            RunStepKind.Review => succeeded ? "Review" : "Failed review",
            _ => succeeded ? "Check" : checkVerdict == CheckVerdict.Blocked ? "Blocked check" : "Failed check",
        };

        return $"{verb} {Card(run)}";
    }

    /// <summary>
    /// The card as a subject names it: <c>#31 — The agent steps</c>, or <c>card</c>.
    /// </summary>
    /// <remarks>
    /// Shared with the coordinator so a retry's "left behind" and "Retry" commits name the card
    /// the way a step's own subject does, rather than a second wording that could drift from it.
    /// </remarks>
    internal static string Card(Run run)
    {
        var card = run.CardNumber is { } number ? $"#{number}" : "card";
        var title = run.CardTitle.Length > 0 ? $" — {run.CardTitle}" : "";

        return $"{card}{title}";
    }
}
