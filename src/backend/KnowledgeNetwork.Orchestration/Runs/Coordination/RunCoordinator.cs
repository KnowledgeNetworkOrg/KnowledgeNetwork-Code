using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.PullRequestText;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepMoves;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>
/// Starts runs and moves them along whatever list of steps each one carries.
/// </summary>
/// <remarks>
/// <b>The engine decides by a step's kind, never its name.</b> Prepare, always first, cuts a
/// working copy; plan, edit, check and review are performed by an agent inside it, each ending in a
/// commit; approve is performed by a person, and the run waits there until they answer; land,
/// always last, pushes the branch and opens the pull request. The first and last
/// are deterministic git and GitHub calls and the ones between are the agent or the person, which is the trust boundary this project is built on — and because the
/// split falls exactly on step edges, a run's picture can show who did each part.
/// <para>
/// It is also the only thing that tells the project board a run is happening — the card taken when
/// a run starts, offered for review when a pull request opens. Both are settings and neither has a
/// default, so a tool nobody has configured changes nobody's board. Nothing here ever writes Done:
/// merging the pull request closes the issue and GitHub's own automation does that.
/// </para>
/// </remarks>
public interface IRunCoordinator
{
    /// <summary>
    /// Records a new run and, when there is room, starts its first step. Returns as soon as the run
    /// exists, not when it finishes — a first clone of a large repository takes minutes, and nothing
    /// should wait on that to draw a card.
    /// </summary>
    /// <remarks>
    /// With no room — the setting's limit of runs is reached, a run is already waiting, or the queue
    /// is held — the run is stored with no move made, <see cref="RunState.Queued"/>, and starts by
    /// itself when its turn comes (#200). The board is not told until it does.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// The list of steps cannot be run at all, or it or the request names an agent that is unknown
    /// or not available, or a model its agent does not offer. Its message is a sentence a person
    /// can read, and no run is created.
    /// </exception>
    Task<Run> StartAsync(StartRunRequest request, CancellationToken cancellationToken = default);

    IReadOnlyList<Run> All();

    Run? Find(string id);

    /// <summary>
    /// The run's steps that have words, in order — each step's file read out of the commit that
    /// sealed it.
    /// </summary>
    /// <remarks>
    /// The material a person reads before answering a gate: the plan, and the reviews since. A step
    /// with no commit, or whose file is not in its commit, has no words and is left out.
    /// </remarks>
    /// <returns>Null if there is no such run.</returns>
    Task<IReadOnlyList<StepWords>?> WordsAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Forgets a run, undoes what it published, and deletes its working copy.
    /// </summary>
    /// <remarks>
    /// Refused until the run has come to rest (#89). Takes no caller token for the undo, for the
    /// reason <see cref="MergeAsync"/> takes none: a browser hanging up mid-undo must not leave the
    /// run forgotten with its pull request still open.
    /// </remarks>
    /// <param name="stopWaiting">Ends only the wait for a pass to unwind, before anything is undone.</param>
    /// <returns>Null if there is no such run; otherwise whether it was discarded.</returns>
    Task<DiscardResult?> DiscardAsync(string id, CancellationToken stopWaiting = default);

    /// <summary>
    /// Answers a run waiting at a person's step: writes the words into that step's file, commits
    /// and pushes it, and carries the run on from there.
    /// </summary>
    /// <remarks>
    /// The only way a waiting run moves, and the machine never answers its own gate. The answer is
    /// sealed before anything else happens, so an answer that could not be sealed leaves the run
    /// waiting rather than half moved. At a Decide decision the answer names which of the three it
    /// was — continue with feedback, continue without resolution, or pause — rather than leaving the
    /// coordinator to read the words back. Pause rests the run: nothing is sealed and nothing is
    /// cancelled, and a later <see cref="ResumeAsync"/> brings the three choices back.
    /// </remarks>
    /// <returns>Null if there is no such run; otherwise whether the answer was taken.</returns>
    Task<AnswerResult?> AnswerAsync(string id, string words, DecideAnswer? answer = null);

    /// <summary>
    /// Cancels a run that is working, waiting at a person's step, or paused at a decision: ends its
    /// agent now, and commits and pushes what the agent left.
    /// </summary>
    /// <remarks>
    /// A cancel ends the attempt, not the run: the working copy and the branch are kept and no pull
    /// request is opened, so a later retry (#74) has everything it needs. A run that has ended is
    /// refused, and so is one whose last step has started — publishing is short, and publishing
    /// half the work is worse than finishing it.
    /// <para>
    /// Takes no caller token, for the reason <see cref="MergeAsync"/> takes none: once the agent
    /// has been ended, a browser hanging up must not leave the cancel half recorded.
    /// </para>
    /// </remarks>
    /// <returns>Null if there is no such run; otherwise whether it was cancelled.</returns>
    Task<CancelResult?> CancelAsync(string id);

    /// <summary>
    /// Retries an ended run: the same run, working copy and branch, carrying on from the step that
    /// ended it, which starts again from its recorded starting point as a fresh agent session.
    /// </summary>
    /// <remarks>
    /// What the ended attempt did is never thrown away: it is already on the branch, or is
    /// committed and pushed first. A failed, an interrupted and a cancelled run retry the same
    /// way; a person's step goes back to waiting and is answered again. A run that has not ended,
    /// a finished run, and a run whose working copy is gone are refused with a sentence. The
    /// agent's session is not resumed, and nothing is ever reset or force-pushed (<c>ADR-003</c>
    /// rules 2–4; <c>STEP_MOVES_SPEC.md</c> §5).
    /// </remarks>
    /// <returns>Null if there is no such run; otherwise whether the run was retried.</returns>
    Task<RetryResult?> RetryAsync(string id);

    /// <summary>
    /// Resumes a run paused at a decision: the decision goes back to waiting, with its three
    /// choices. Nothing is cancelled and no pass starts.
    /// </summary>
    /// <remarks>
    /// A paused run is still live, so it is not retried: only leaving Paused is a resume. A run in
    /// any other state is refused with a sentence.
    /// </remarks>
    /// <returns>Null if there is no such run; otherwise whether the run was resumed.</returns>
    Task<ResumeResult?> ResumeAsync(string id);

    /// <summary>
    /// The runs waiting to start, how many hold a place under the limit, and whether the queue is
    /// held.
    /// </summary>
    RunQueue Queue();

    /// <summary>
    /// Releases a queue that a run's allowance ending is holding, and starts the waiting runs there
    /// is room for.
    /// </summary>
    /// <remarks>
    /// Only a person does this. The allowance event carries no reset time, so the tool cannot tell
    /// when starting runs would work again. The step that held the queue is marked, so the same run
    /// running out again after a retry holds it again.
    /// </remarks>
    /// <returns>False when the queue is not held.</returns>
    bool ReleaseQueue();

    /// <summary>
    /// Merges the run's pull request, moves its card if that moment is mapped, and forgets the run.
    /// </summary>
    /// <remarks>
    /// The last thing a person does with a run, and the only moment the tool merges anything:
    /// whether to merge is their decision, expressed by pressing the button, and never a step the
    /// run reaches on its own.
    /// <para>
    /// Takes no caller token, on purpose. The merge is the one irreversible act here, and
    /// <c>gh</c> may already have merged by the time a caller could hang up, so this whole sequence
    /// is tied to the tool stopping rather than to the request that asked. Cancelling it partway
    /// would strand a merged pull request behind an unmoved card and an uncleared run.
    /// </para>
    /// </remarks>
    /// <param name="stopWaiting">
    /// Ends only the wait for a pass to unwind, before anything is merged, so a person who gives up
    /// or a tool that is stopping is not held by it.
    /// </param>
    /// <returns>Null if there is no such run.</returns>
    /// <exception cref="GitHubCliException">GitHub refused the merge.</exception>
    Task<MergeResult?> MergeAsync(string id, CancellationToken stopWaiting = default);

    /// <summary>
    /// Visits every stored run once, meant to be called right after the tool starts.
    /// </summary>
    /// <remarks>
    /// No run survives a restart live — the agent process, this coordinator's background task and
    /// the narration are all gone with the process that made them. A run left with a step
    /// <c>Running</c> is ended where it stood rather than shown as working forever. Then it sweeps
    /// away the working copies no stored run names, which a process that stopped holding runs
    /// would otherwise strand on disk.
    /// </remarks>
    Task EndInterruptedRunsAsync(CancellationToken cancellationToken = default);
}

public sealed class RunCoordinator(
    IRunStore runs,
    IWorkspaceProvider workspaces,
    ITaskBriefBuilder briefs,
    IAgentStepRunner steps,
    IPersonStepRunner personSteps,
    IAgentHarnessRegistry agents,
    IAgentModels agentModels,
    ILandingStep landing,
    IBaseMerge baseMerge,
    IPullRequestClient pullRequests,
    IBranchClient branches,
    IStepCommits commits,
    PullRequestWords pullRequestWords,
    IRunStatusReporter reporter,
    IBoardStatusWriter board,
    IRunEventHub events,
    IWorkflowSource workflows,
    IMachinePower power,
    IOptionsMonitor<RunOptions> runOptions,
    TimeProvider time,
    ILogger<RunCoordinator> logger,
    ILoggerFactory loggerFactory) : IRunCoordinator, IDisposable
{
    /// <summary>
    /// Steps outlive the web request that asked for them, so they must not be cancelled when it
    /// ends. They are cancelled when the application stops, or when a person cancels their run
    /// through the run's own <see cref="LiveAttempt"/>.
    /// </summary>
    private readonly CancellationTokenSource _stopping = new();

    private readonly CoordinatorParts _parts = new(
        runs,
        workspaces,
        briefs,
        steps,
        landing,
        baseMerge,
        pullRequests,
        branches,
        commits,
        pullRequestWords,
        reporter,
        board,
        events,
        power,
        runOptions,
        time,
        loggerFactory);

    public async Task<Run> StartAsync(StartRunRequest request, CancellationToken cancellationToken = default)
    {
        var list = workflows.Steps();

        if (RunStartChecks.Unrunnable(list) is { } refusal)
        {
            throw new ArgumentException(refusal);
        }

        var agent = AgentAndModelChoice.Named(request.Agent) ?? "claude";
        var reviewer = AgentAndModelChoice.Named(request.Reviewer);

        // A step may name its own agent (ADR-006), and that name must be one this tool can run
        // before a run exists, in the same sentence as the run's own. A step that names none is
        // not an error: the choice made at start is stamped on it below.
        var stepAgents = list.Select(step => AgentAndModelChoice.Named(step.Agent)).OfType<string>().ToList();
        string?[] named = [agent, reviewer, .. stepAgents];

        foreach (var name in named)
        {
            if (name is not null && !agents.Supports(name))
            {
                throw new ArgumentException(
                    $"Unknown agent '{name}'. Known agents: {string.Join(", ", agents.Names)}.");
            }
        }

        // Asked only once every name is known, because asking starts each agent's own program.
        var listed = await agentModels.ListAsync(cancellationToken);

        var writing = AgentAndModelChoice.Chosen(agent, AgentAndModelChoice.Named(request.Model), listed);
        var reviewing = AgentAndModelChoice.Chosen(
            reviewer ?? AgentAndModelChoice.OtherThan(writing.Agent, listed), AgentAndModelChoice.Named(request.ReviewerModel), listed);

        // A step that names its own agent keeps its model unchecked: that is the workflow's
        // configuration, and #162 does not second-guess a configured one. Its agent still has to be
        // able to run at all.
        foreach (var name in stepAgents)
        {
            AgentAndModelChoice.Available(name, listed);
        }

        // A step that names only a model takes its agent from the choice above, so nobody ever
        // configured that pairing: it is judged like a model chosen at start, and stored as that
        // agent spells it. Stamped here, before a run exists, because a refusal comes from it.
        var steps = list.Select(step => AgentAndModelChoice.Stamped(step, writing, reviewing, reviewer, listed)).ToList();

        // A card run again while an earlier run of it is still on the board sits where that run
        // moved it, so the column Discard puts it back in is the earliest run's — even if the
        // person moved the card by hand in between.
        var startedFrom = runs.All()
            .Where(other => request.ItemId is { Length: > 0 } && other.ItemId == request.ItemId)
            .OrderBy(other => other.StartedAt)
            .Select(other => other.StartedFromStatus)
            .FirstOrDefault(status => status is not null)
            ?? request.StartedFromStatus;

        // The loops' limits are the person's settings as they stand now, and the run keeps them: a
        // setting changed later never moves the limit under a run already going, nor under its retry.
        var limits = runOptions.CurrentValue;
        var numbered = Workflow.NewSteps(steps.Select(step => AgentAndModelChoice.Limited(step, limits)));

        var run = new Run
        {
            Id = WorkspaceNames.NewId(),
            Repository = request.Repository.Trim(),
            Agent = writing.Agent,
            CardNumber = request.CardNumber,
            CardTitle = request.CardTitle?.Trim() ?? "",
            CardUrl = request.CardUrl,
            ItemId = request.ItemId,
            StartedFromStatus = startedFrom,
            StartedAt = DateTimeOffset.UtcNow,
            Steps = numbered,
            NextStepId = numbered.Count + 1,
        };

        return _parts.Queueing.StartOrQueue(run, StartFresh, TryStartQueued, _stopping.Token);
    }

    /// <summary>Makes a fresh attempt for a run the queue is starting, and launches its work.</summary>
    private void StartFresh(string runId)
    {
        var attempt = _parts.Live.Begin(runId, _stopping.Token);

        _parts.Walking.Launch(
            runId,
            attempt,
            () => _parts.Walking.WorkAsync(runId, attempt, _stopping.Token),
            StartWaitingRuns,
            _stopping.Token);
    }

    /// <summary>Starts a waiting run under its one-writer slot, or leaves it alone.</summary>
    private bool TryStartQueued(string runId)
    {
        if (!_parts.Live.TryHoldWriter(runId))
        {
            return false;
        }

        try
        {
            // Null when the run was discarded or cancelled since it was read.
            if (_parts.StepMoves.Moving(runId, RunWorkspaces.PreparePosition, StepEvent.Start) is null)
            {
                return false;
            }

            StartFresh(runId);

            return true;
        }
        finally
        {
            _parts.Live.ReleaseWriter(runId);
        }
    }

    private void StartWaitingRuns() => _parts.Queueing.StartWaitingRuns(TryStartQueued, _stopping.Token);

    /// <summary>
    /// How many runs have background work under way in this process. Nothing in the coordinator
    /// reads it to decide anything; it is for tests, to know when the background work has come to
    /// rest.
    /// </summary>
    public int PassesUnderWay => _parts.Walking.PassesUnderWay;

    public RunQueue Queue() => _parts.Queueing.Queue();

    public bool ReleaseQueue() => _parts.Queueing.ReleaseQueue(TryStartQueued, _stopping.Token);

    public IReadOnlyList<Run> All() => runs.All();

    public Run? Find(string id) => runs.Find(id);

    public async Task<IReadOnlyList<StepWords>?> WordsAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        // A run that never got its working copy has nothing readable yet, which is an empty answer
        // rather than a refusal: the page has a run to draw, just no words for it. A copy already
        // gone — deleted by hand, or lost on a restart — is the same answer, because git cannot be
        // asked anything in a folder that is not there.
        if (run.Directory is not { Length: > 0 } directory || !Directory.Exists(directory))
        {
            return [];
        }

        var words = new List<StepWords>();

        for (var position = 0; position < run.Steps.Count; position++)
        {
            var step = run.Steps[position];

            // No commit means the step left nothing sealed anywhere: a step not reached yet, a
            // person's gate still waiting, or one whose commit failed. None of those has words.
            if (step.Commit is not { Length: > 0 } commit)
            {
                continue;
            }

            string text;

            try
            {
                text = await commits.FileAsync(
                    directory, commit, StepFiles.PathOf(run, step.Id, step), cancellationToken);
            }
            catch (GitCommandException)
            {
                // The copy may have gone away between two reads — a Discard releasing it partway
                // through this one — or one git may have taken too long. Either way this step has
                // no words, and a timeout leaves the steps around it readable. A copy that is
                // really gone fails fast on ProcessRunner's own directory check, so the steps
                // after it cost almost nothing to ask and come back empty too.
                continue;
            }

            // A missing file is the ordinary answer for a step stored before files existed, and for
            // one whose file could not be written. It has no words to show, so it is left out
            // rather than shown as an empty step the page would have to explain.
            if (text.Length > 0)
            {
                words.Add(new StepWords { Position = position, Name = step.Name, Words = text });
            }
        }

        return words;
    }

    public async Task<DiscardResult?> DiscardAsync(string id, CancellationToken stopWaiting = default)
    {
        // Held for the whole undo.
        if (!_parts.Live.TryHoldWriter(id))
        {
            return runs.Find(id) is null
                ? null
                : DiscardRefused("This run is already being answered or cancelled.");
        }

        try
        {
            return await DiscardHeldAsync(id, undoPublished: true, stopWaiting);
        }
        finally
        {
            _parts.Live.ReleaseWriter(id);
        }
    }

    /// <summary>The discard itself, with the run's one-writer slot already held by the caller.</summary>
    /// <param name="undoPublished">
    /// False only for <see cref="MergeAsync"/>, which knows it just merged, so nothing rests on
    /// GitHub already reading the pull request as merged.
    /// </param>
    private async Task<DiscardResult?> DiscardHeldAsync(
        string id, bool undoPublished, CancellationToken stopWaiting = default)
    {
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        if (!run.State.IsEnded())
        {
            return DiscardRefused("This run has not ended, so cancel it first, then discard it.");
        }

        await _parts.Live.UnwoundAsync(id, stopWaiting, _stopping.Token);

        if (_parts.Live.IsStopping(id))
        {
            return DiscardRefused("This run is still stopping, so try again in a moment.");
        }

        if (undoPublished)
        {
            await _parts.PublishedWork.UndoPublishedAsync(run, _stopping.Token);

            // The undo was cut short, so the run is kept for a Discard after the restart to finish.
            if (_stopping.IsCancellationRequested)
            {
                return DiscardRefused("The tool is stopping, so the run is kept to be discarded once it starts again.");
            }
        }

        var workspace = _parts.Workspaces.Take(run);

        if (workspace is not null)
        {
            try
            {
                await workspaces.ReleaseAsync(workspace, _stopping.Token);
            }
            catch (Exception ex)
            {
                // Losing the folder is untidy; refusing to forget the run because of it would be
                // worse, because then the board keeps a row nobody can clear.
                logger.LogWarning(ex, "Could not release the working copy for run {RunId}", id);
            }
        }

        // Ends any browser tab still watching this run's transcript and frees what it was holding
        // for one, rather than leaving it to answer for a run that no longer exists.
        events.Forget(id);

        runs.Remove(id);

        // Work under way settles its own attempt; a run waiting at a gate has none left to do it.
        if (_parts.Live.TryGet(id, out var attempt))
        {
            lock (attempt)
            {
                if (!attempt.Settled && !attempt.Cancelling && attempt.Work.IsCompleted)
                {
                    _parts.Live.Settle(id, attempt);
                }
            }
        }

        // The run may have been the one holding the queue.
        StartWaitingRuns();

        return new DiscardResult { Succeeded = true, Detail = "The run was discarded." };
    }

    /// <summary>The one sentence a run that cannot be discarded is told, for the caller to hand on.</summary>
    private static DiscardResult DiscardRefused(string detail) => new() { Succeeded = false, Detail = detail };

    public async Task<AnswerResult?> AnswerAsync(string id, string words, DecideAnswer? answer = null)
    {
        // One writer per run. The window disables its box once an answer is sent, and this makes the
        // endpoint itself refuse a second answer that races the first, or a cancel, rather than
        // letting two commits and two continuations run over each other in one working copy.
        if (!_parts.Live.TryHoldWriter(id))
        {
            return Refused("This run is already being answered or cancelled.");
        }

        try
        {
            // Read only with the lock held. A request that read the run before taking it could be
            // carrying a snapshot of a gate that another answer has since sealed, and answering from
            // that snapshot would seal the gate twice and start a second walk over one working copy.
            if (runs.Find(id) is not { } run)
            {
                return null;
            }

            if (WaitingAt(run) is not { } position)
            {
                return Refused("This run is not waiting for a person to answer.");
            }

            var step = run.Steps[position];
            var deciding = LoopRules.IsDecision(step);

            // A decision is answered by its choice, which its move names (ADR-009 §5). Words alone
            // there would be recorded as a plain answer and resolve nothing, leaving the loop
            // neither carried on nor ended.
            if (deciding && answer is null)
            {
                return Refused(step.Origin == RunStepOrigin.LockedFiles
                    ? "This run is at a decision: choose allow, drop or pause."
                    : "This run is at a decision: choose continue with feedback, continue without resolution or pause.");
            }

            // Each decision offers its own choices: a loop's carry on, a locked-files decision's
            // Allow and Drop (ADR-010, addendum of 2026-10-13).
            if (deciding && !LoopRules.ChoicesAt(step).Contains(answer!.Value))
            {
                return Refused($"This decision does not offer {answer}.");
            }

            // Pause is not an answer to the loop: the run rests where it is, nothing is sealed and
            // nothing is cancelled. This request already holds the run's one writer slot.
            if (deciding && answer == DecideAnswer.Pause)
            {
                if (_parts.StepMoves.Moving(id, position, StepEvent.Pause) is null)
                {
                    return runs.Find(id) is null
                        ? null
                        : Refused("The run had moved on and could not be paused.");
                }

                logger.LogInformation("Run {RunId} was paused at {Step}.", id, run.Steps[position].Name);

                return new AnswerResult { Succeeded = true, Detail = "The run was paused." };
            }

            var attempt = _parts.Live.AttemptFor(id, _stopping.Token);

            PersonStepResult result;

            try
            {
                result = await personSteps.AnswerAsync(run, position, words, attempt.Token, deciding ? answer : null);
            }
            catch (Exception ex)
            {
                // The same boundary the agent loop keeps: nothing a step runner throws should reach
                // a caller as a crash. An exception this late sealed nothing, so the run is left
                // where it was — still waiting, and answerable again once the cause is dealt with.
                logger.LogError(
                    ex, "Run {RunId} could not take the answer at {Step}", id, run.Steps[position].Name);

                return Refused("The answer could not be written, so the run is still waiting.");
            }

            if (!result.Succeeded)
            {
                // Nothing was sealed, so the run is left exactly where it was, still waiting.
                return Refused(result.Detail);
            }

            // The caller names the event: at a decision the answer itself, so the choice outlives
            // the process (ADR-009 §5). Pause rested the run and never reaches here.
            var answered = !deciding ? StepEvent.Answer : answer switch
            {
                DecideAnswer.ContinueWithFeedback => StepEvent.ContinueWithFeedback,
                DecideAnswer.ContinueWithoutResolution => StepEvent.ContinueWithoutResolution,
                DecideAnswer.Allow => StepEvent.Allow,
                DecideAnswer.Drop => StepEvent.Drop,
                _ => StepEvent.Answer,
            };

            var choice = deciding ? answer : null;

            // The loop decides before the write, so its change is written with the answer that
            // decided it (#194, #268). An answer the loop cannot take is still recorded, with only
            // a warning.
            var decision = choice is { } decisionAnswer
                ? LoopRules.AfterAnswer(run, position, decisionAnswer)
                : null;

            if (decision?.NotTakenWarning is { } warning)
            {
                logger.LogWarning(warning, id);
            }

            // The answer is recorded in the same write as its sentence, so the reason is read back
            // without the ending even when the loop takes no change after it.
            Run? recorded;

            try
            {
                recorded = _parts.StepMoves.Moving(
                    id,
                    position,
                    answered,
                    choice is { } chosen && run.Steps[position].Detail is { } reason
                        ? LoopRules.AnsweredSentence(reason, chosen)
                        : result.Detail,
                    otherChanges: current =>
                    {
                        var answeredRun = current
                            .Recording(position, result.Commit, sessionId: null)
                            .WithStep(position, step => step with { Decision = choice ?? step.Decision });

                        return decision?.Change is { } change ? answeredRun.Applying(change) : answeredRun;
                    });
            }
            catch (InvalidOperationException ex)
            {
                // One write, so the store rolled the answer back with its loop's change and the run
                // still waits at the decision, where the person can answer it again (#194, #268).
                logger.LogError(
                    ex, "Run {RunId} could not record the answer at {Step} with its loop's change", id, run.Steps[position].Name);

                return Refused("The answer could not be recorded, so the run is still waiting.");
            }

            if (recorded is null)
            {
                return runs.Find(id) is null
                    ? null
                    : Refused("The answer was sealed, but the run had moved on and could not record it.");
            }

            if (decision is { Change: not null } decided && choice is { } logged)
            {
                _parts.LoopLog.LogAfterAnswer(id, logged, decided);
            }

            // The answer is a step that wrote a commit, so the draft's account is one step stale
            // the moment it lands: rebuilt before the run carries on. Both happen after this
            // request returns — the rebuild asks GitHub, and what comes next is an agent's work —
            // so a person who sent an answer is not left holding a browser connection open.
            // A restart closed every transcript, and this answer's next pass would publish into one.
            events.Reopen(id);

            _parts.Walking.Launch(
                id,
                attempt,
                async () =>
                {
                    await _parts.DraftPullRequests.KeepPullRequestCurrentAsync(id, position, _stopping.Token);
                    await _parts.Walking.ContinueAsync(id, position + 1, attempt, _stopping.Token);
                },
                StartWaitingRuns,
                _stopping.Token);

            logger.LogInformation("Run {RunId} was answered at {Step}.", id, run.Steps[position].Name);

            return new AnswerResult { Succeeded = true, Detail = result.Detail };
        }
        finally
        {
            _parts.Live.ReleaseWriter(id);
        }
    }

    public async Task<CancelResult?> CancelAsync(string id)
    {
        // The same one-writer slot an answer takes, so a cancel never races an answer being sealed
        // into the same working copy.
        if (!_parts.Live.TryHoldWriter(id))
        {
            return runs.Find(id) is null ? null : CancelRefused("This run is already being answered or cancelled.");
        }

        try
        {
            return await CancelHeldAsync(id);
        }
        finally
        {
            _parts.Live.ReleaseWriter(id);

            // A waiting run is skipped by the queue while it is being cancelled. When the cancel was
            // refused, nothing else would offer it a place again until a run ends. When it succeeded,
            // a run waiting for a person or paused has just given its place back, and no pass is
            // under way to offer it.
            StartWaitingRuns();
        }
    }

    /// <summary>The cancel itself, with the run's one-writer slot already held by the caller.</summary>
    /// <remarks>
    /// The order is the point: the agent is ended first and its work left to come to rest, then
    /// what it left is committed, then the row records the cancel, and only then is the transcript
    /// closed — so nothing can publish into a transcript after it has been closed. The working
    /// copy is never released.
    /// </remarks>
    private async Task<CancelResult?> CancelHeldAsync(string id)
    {
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        if (Uncancellable(run) is { } early)
        {
            return CancelRefused(early);
        }

        var attempt = _parts.Live.AttemptFor(id, _stopping.Token);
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
                _parts.Live.Settle(id, attempt);
            }
        }

        if (refusal is not null)
        {
            return CancelRefused(refusal);
        }

        try
        {
            // Reaches the agent, not only the record: cancelling a streaming process kills its
            // whole process tree.
            await attempt.Source.CancelAsync();

            // Never faults: Launch logs whatever the work let escape.
            await attempt.Work;

            return await CancelAtRestAsync(id);
        }
        finally
        {
            lock (attempt)
            {
                _parts.Live.Settle(id, attempt);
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
    private async Task<CancelResult?> CancelAtRestAsync(string id)
    {
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        // The run may have reached an ending of its own while the cancel waited for it — a step
        // that failed just before. That ending is what happened, so it is kept.
        if (run.State.IsEnded() || run.CurrentPosition is not { } position)
        {
            return CancelRefused("This run ended by itself before it could be cancelled.");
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
                    commit = await steps.RecordCancelAsync(run, position, _stopping.Token);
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
                ? await _parts.DraftPullRequests.CloseUnrecordedAsync(run, cancelled, _stopping.Token)
                : await _parts.DraftPullRequests.CloseDraftAsync(run, cancelled, _stopping.Token);

            if (_parts.StepMoves.Moving(
                    id,
                    position,
                    StepEvent.Cancel,
                    detail,
                    otherChanges: current => current.Recording(position, commit, sessionId: null)) is null)
            {
                return runs.Find(id) is null
                    ? null
                    : CancelRefused("This run ended by itself before it could be cancelled.");
            }

            logger.LogInformation("Run {RunId} was cancelled at {Step}.", id, step.Name);

            return new CancelResult { Succeeded = true, Detail = $"The run was cancelled at {Name(step)}." };
        }
        finally
        {
            events.Close(id);
        }
    }

    /// <summary>The one sentence a run that cannot be cancelled is told, for the caller to hand on.</summary>
    private static CancelResult CancelRefused(string detail) => new() { Succeeded = false, Detail = detail };

    public async Task<RetryResult?> RetryAsync(string id)
    {
        // The same one-writer slot an answer and a cancel take, so a retry never races one of
        // them, or another retry, in the same working copy.
        if (!_parts.Live.TryHoldWriter(id))
        {
            return runs.Find(id) is null
                ? null
                : RetryRefused("This run is already being answered, cancelled or retried.");
        }

        try
        {
            // Read only with the slot held, so a request that read the run before taking it cannot
            // retry from a snapshot another answer, cancel or retry has since moved past.
            if (runs.Find(id) is not { } run)
            {
                return null;
            }

            // A run that is working, waiting at a person's step, or stopped between two steps has
            // not ended; a finished run has nothing to go back to.
            if (!run.State.IsEnded())
            {
                return RetryRefused("This run has not ended, so there is nothing to retry.");
            }

            if (run.State is RunState.Finished)
            {
                return RetryRefused("This run has finished, so there is nothing to retry.");
            }

            // The ended step is the run's one step that failed, was interrupted or was cancelled.
            if (run.CurrentPosition is not { } position)
            {
                return RetryRefused("This run has no step to retry.");
            }

            var step = run.Steps[position];

            // Prepare has no working copy to go back to, and neither has a run that never made one.
            if (step.Kind == RunStepKind.Prepare || run.Directory is not { Length: > 0 } directory)
            {
                return RetryRefused("This run has no working copy to retry from, so run the card again.");
            }

            if (!Directory.Exists(directory))
            {
                return RetryRefused("This run's working copy is gone, so run the card again.");
            }

            if (_parts.Workspaces.Find(run) is null)
            {
                return RetryRefused("This run's working copy cannot be rebuilt, so run the card again.");
            }

            // A tool's or an agent's step that started but recorded no starting point cannot be
            // taken back to the point it began at (#190). A step that ended before it began changed
            // nothing, and a person's step never started.
            var wentBack = step.Performer != RunPerformer.Person && step.StartedAt is not null;

            if (wentBack && step.StartCommit is not { Length: > 0 })
            {
                return RetryRefused("This step started but recorded no starting point, so it cannot be retried.");
            }

            // The last pass in this process may still be unwinding, and its failure report could
            // reach the board after this retry reports Started.
            if (_parts.Live.TryGet(id, out var resting) && !resting.Work.IsCompleted)
            {
                return RetryRefused("This run's last attempt is still coming to rest, so it cannot be retried yet.");
            }

            var name = Name(step);
            var attempt = step.Attempt;
            string? head;

            try
            {
                // What the ended attempt left is committed, never discarded.
                if (await commits.AnythingChangedAsync(directory, _stopping.Token))
                {
                    await _parts.RetryCommits.CommitLeftBehindAsync(run, position, step, directory, attempt, _stopping.Token);
                }

                if (wentBack)
                {
                    await _parts.RetryCommits.GoBackAsync(run, position, step, directory, name, attempt, _stopping.Token);
                }

                head = step.Performer == RunPerformer.Person
                    ? null
                    : await commits.HeadAsync(directory, _stopping.Token);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Run {RunId} could not record its retry", id);

                return RetryRefused(
                    "What the run left could not be committed, so it was not retried. Its commits "
                    + "so far are kept, and it can be retried again.");
            }

            // The attempt goes up and the step's fields are cleared; a person's step goes back to Waiting.
            if (_parts.StepMoves.Moving(id, position, StepEvent.Retry, startCommit: head) is not { } moved)
            {
                return RetryRefused(
                    "The run could not be moved back to the step, so it was not retried. What it "
                    + "left is committed, and it can be retried again.");
            }

            events.Reopen(id);

            if (run.PullRequestNumber is { } number)
            {
                try
                {
                    await pullRequests.ReopenAsync(run.Repository, number, _stopping.Token);
                }
                catch (Exception ex)
                {
                    // GitHub may refuse because an interrupt left the draft open, which is not a
                    // reason to stop a retry that has already made its move.
                    logger.LogWarning(ex, "Run {RunId} could not reopen its pull request #{Number}", id, number);
                }
            }
            else
            {
                // A fresh run stands with only the steps before the ended one behind it, so the
                // draft is offered at the last step before the boundary, not the ended step itself:
                // otherwise retrying a step before the boundary would open a draft too early.
                await _parts.DraftPullRequests.KeepPullRequestCurrentAsync(id, position - 1, _stopping.Token);
            }

            await reporter.ReportAsync(moved, RunMoment.Started, _stopping.Token);

            if (step.Performer == RunPerformer.Person)
            {
                logger.LogInformation("Run {RunId} was retried and waits again at {Step}.", id, step.Name);

                // No pass of this run will end to say so, and the retry may have ended a hold.
                StartWaitingRuns();

                return new RetryResult
                {
                    Succeeded = true,
                    Detail = $"The run was retried at {name}; it waits for an answer.",
                };
            }

            var next = _parts.Live.Begin(id, _stopping.Token);

            _parts.Walking.Launch(
                id,
                next,
                () => _parts.Walking.ContinueAsync(id, position, next, _stopping.Token),
                StartWaitingRuns,
                _stopping.Token);

            // Retrying the run that held the queue ends the hold, and the retried run takes a place
            // even when none is free: a retry never queues.
            StartWaitingRuns();

            logger.LogInformation(
                "Run {RunId} was retried at {Step} as attempt {Attempt}.", id, step.Name, attempt + 1);

            return new RetryResult
            {
                Succeeded = true,
                Detail = $"The run was retried at {name} as attempt {attempt + 1}.",
            };
        }
        finally
        {
            _parts.Live.ReleaseWriter(id);
        }
    }

    public async Task<ResumeResult?> ResumeAsync(string id)
    {
        // The same one-writer slot an answer, a cancel and a retry take.
        if (!_parts.Live.TryHoldWriter(id))
        {
            return runs.Find(id) is null
                ? null
                : ResumeRefused("This run is already being answered, cancelled or resumed.");
        }

        try
        {
            if (runs.Find(id) is not { } run)
            {
                return null;
            }

            // Only a paused run is resumed: it is still live, so it is not retried, and any other
            // state is not resting.
            if (run.State is not RunState.Paused)
            {
                return ResumeRefused("This run is not paused, so there is nothing to resume.");
            }

            var position = run.Steps.ToList().FindIndex(step => step.State == RunStepState.Paused);

            if (position < 0)
            {
                return ResumeRefused("This run is not paused, so there is nothing to resume.");
            }

            // The decision goes back to waiting already reached, so its three choices are offered
            // again. No pass starts: the run kept its place while paused, and keeps it.
            if (_parts.StepMoves.Moving(id, position, StepEvent.Resume) is null)
            {
                return ResumeRefused("The run could not be moved back to its decision, so it was not resumed.");
            }

            logger.LogInformation("Run {RunId} was resumed and waits again at {Step}.", id, run.Steps[position].Name);

            // The run kept its place while paused, but the queue is still offered, because a hold
            // may have ended while it rested.
            StartWaitingRuns();

            return new ResumeResult
            {
                Succeeded = true,
                Detail = $"The run was resumed at {Name(run.Steps[position])}; it waits for an answer.",
            };
        }
        finally
        {
            _parts.Live.ReleaseWriter(id);
        }
    }

    /// <summary>The one sentence a run that cannot be retried is told, for the caller to hand on.</summary>
    private static RetryResult RetryRefused(string detail) => new() { Succeeded = false, Detail = detail };

    /// <summary>The one sentence a run that cannot be resumed is told, for the caller to hand on.</summary>
    private static ResumeResult ResumeRefused(string detail) => new() { Succeeded = false, Detail = detail };

    /// <summary>The step a run is sitting at when a person owes it an answer, or null.</summary>
    /// <remarks>
    /// The first step that has not succeeded, and only when a person performs it, it is still
    /// waiting, and the run has actually reached it. Every step starts waiting, so the moment it
    /// began waiting is what tells a gate the run has arrived at from one it has not walked to yet
    /// — without it, answering one gate would open the next one early. A run that failed after its
    /// gate is not waiting, and answering it then would be answering something already answered —
    /// retrying a failed run is a different card.
    /// </remarks>
    private static int? WaitingAt(Run run)
    {
        var position = run.CurrentPosition;

        return position is { } at
            && run.Steps[at] is
            {
                Performer: RunPerformer.Person,
                State: RunStepState.Waiting,
                StartedAt: not null,
            }
                ? at
                : null;
    }

    /// <summary>
    /// The one sentence a run that cannot take this answer is told, for the caller to hand on.
    /// </summary>
    private static AnswerResult Refused(string detail) => new() { Succeeded = false, Detail = detail };

    public async Task<MergeResult?> MergeAsync(string id, CancellationToken stopWaiting = default)
    {
        // The slot a discard takes, so a discard cannot read the pull request as open and undo it
        // while this merges it.
        if (!_parts.Live.TryHoldWriter(id))
        {
            return runs.Find(id) is null
                ? null
                : new MergeResult { Succeeded = false, Detail = "This run is busy with something else, so try again in a moment." };
        }

        try
        {
            return await MergeHeldAsync(id, stopWaiting);
        }
        finally
        {
            _parts.Live.ReleaseWriter(id);
        }
    }

    /// <summary>The merge itself, with the run's one-writer slot already held by the caller.</summary>
    private async Task<MergeResult?> MergeHeldAsync(string id, CancellationToken stopWaiting)
    {
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        // A run whose pull request was never opened — it produced nothing, or its landing failed —
        // has nothing to merge. This is a request that does not apply rather than a failure, so it
        // comes back as a sentence instead of an exception.
        if (run.PullRequestNumber is not { } number)
        {
            return new MergeResult
            {
                Succeeded = false,
                Detail = "This run has no pull request, so there is nothing to merge.",
            };
        }

        // A number alone is not enough to merge on: a run that failed after its draft opened still
        // carries one, pointing at the draft it closed. Only a finished run has a pull request that
        // is ready, so anything else is the same kind of request that does not apply — said in a
        // sentence rather than left for GitHub to refuse.
        if (run.State is not RunState.Finished)
        {
            return new MergeResult
            {
                Succeeded = false,
                Detail = "This run did not finish, so its pull request is not ready to merge.",
            };
        }

        // Checked before merging, so the discard after the merge is never refused.
        await _parts.Live.UnwoundAsync(id, stopWaiting, _stopping.Token);

        if (_parts.Live.IsStopping(id))
        {
            return new MergeResult { Succeeded = false, Detail = "This run is still stopping, so try again in a moment." };
        }

        // The one irreversible act, and the only thing here allowed to fail loudly: if GitHub
        // refuses, the run is left exactly as it was, pull request open and all. Tied to the tool
        // stopping rather than to the caller, because a browser that hangs up mid-merge must not
        // cancel a merge GitHub may already have done — that would leave the card unmoved and the
        // run uncleared, with the pull request closed as merged.
        //
        // A refusal for a conflict is the one the person can act on, so it is said in a sentence
        // about the conflict rather than left as gh's own command-line wording (#167). Every other
        // refusal is still thrown. gh says "is not mergeable: …" for a missing review or a branch
        // behind its base too, so only the ending it gives a conflict is matched.
        try
        {
            await pullRequests.MergeAsync(run.Repository, number, _stopping.Token);
        }
        catch (GitHubCliException ex) when (
            ex.Message.Contains("merge commit cannot be cleanly created", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation(
                "Run {RunId} could not merge pull request #{Number}: it conflicts with {Base}.",
                id, number, run.BaseBranch);

            return new MergeResult
            {
                Succeeded = false,
                Detail = $"GitHub cannot merge this pull request because it conflicts with {run.BaseBranch}.",
            };
        }

        // Told while the run still exists, because the reporter reads the run to find its card.
        // Unmapped by default like every other moment, so a tool nobody configured moves nothing.
        await reporter.ReportAsync(run, RunMoment.PullRequestMerged, _stopping.Token);

        // The work is on the base branch now, and the run has nothing left to look at, so it and
        // its working copy go. Discard's undo is skipped: what it would undo is what was just merged.
        await DiscardHeldAsync(id, undoPublished: false);

        logger.LogInformation("Run {RunId} merged pull request #{Number} and was discarded.", id, number);

        return new MergeResult
        {
            Succeeded = true,
            Detail = $"Merged pull request #{number} and cleared the run away.",
        };
    }

    /// <summary>
    /// Ends every run a restart left mid-step or between two steps, as interrupted.
    /// </summary>
    /// <remarks>
    /// The step the run is sitting at is ended when the tool or an agent performs it: one that was
    /// running, or one that never began because the process ended first (<c>STEP_MOVES_SPEC.md</c>
    /// §4, C2 and C4). It does not start by itself, so no agent spends money unattended, and a
    /// person resumes it. A step a person performs is left waiting and marked reached, so it can be
    /// answered — nothing was lost when the tool stopped. The project board is never told: moving a
    /// card backwards because a machine was switched off is worse than leaving it where its owner
    /// put it. Every stored run's transcript is closed regardless, or a tab that opens a finished
    /// run's transcript after a restart waits forever for an end that will now never arrive.
    /// <para>
    /// A queued run is left alone, and its transcript is not closed: a closed stream drops every
    /// later event, so the run's transcript would stay empty once it starts. It still waits after
    /// the restart, and starts here if there is room and nothing holds the queue (#200). A paused
    /// run is left paused, still holding its place, as is a run waiting for a person.
    /// </para>
    /// </remarks>
    public async Task EndInterruptedRunsAsync(CancellationToken cancellationToken = default)
    {
        foreach (var run in runs.All())
        {
            if (RunQueueing.IsQueued(run))
            {
                continue;
            }

            if (run.CurrentPosition is { } position)
            {
                var step = run.Steps[position];

                if (step.State == RunStepState.Running
                    && step.Performer is RunPerformer.Tool or RunPerformer.Agent)
                {
                    _parts.StepMoves.Moving(run.Id, position, StepEvent.Interrupt, "The tool was stopped before this step finished.");
                }
                else if (step.State == RunStepState.Waiting
                    && step.Performer is RunPerformer.Tool or RunPerformer.Agent)
                {
                    _parts.StepMoves.Moving(run.Id, position, StepEvent.Interrupt, "The tool stopped before this step began.");
                }
                else if (step.State == RunStepState.Waiting
                    && step.Performer == RunPerformer.Person
                    && step.StartedAt is null)
                {
                    runs.Update(run.Id, current => current.Waiting(position));
                }
            }

            events.Close(run.Id);
        }

        await _parts.Sweep.SweepUnownedAsync(cancellationToken);

        StartWaitingRuns();
    }

    internal static string Name(RunStep step) => step.Name.ToLowerInvariant();

    public void Dispose()
    {
        // Cancelled and deliberately never disposed. A run mid-step unwinds after this returns and
        // still reads _stopping.Token on its way out, which throws on a disposed source (#160). A
        // source with no timer and no linked tokens holds nothing that needs freeing. No run's own
        // source is disposed here either, for the same reason: each goes once its work is at rest.
        _parts.Queueing.Dispose();
        _stopping.Cancel();
    }
}
