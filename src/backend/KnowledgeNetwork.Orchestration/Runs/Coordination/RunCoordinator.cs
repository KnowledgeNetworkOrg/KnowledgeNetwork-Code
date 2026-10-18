using System.Collections.Concurrent;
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
    /// <summary>Prepare is always the first step; ADR-004 fixes it there, as it fixes land last.</summary>
    private const int PreparePosition = 0;

    /// <summary>
    /// How long a merge or a discard waits for an ended run's pass to finish unwinding. A pass
    /// rebuilding its description and telling the board takes a few seconds; one stuck for longer
    /// is refused rather than held.
    /// </summary>
    private static readonly TimeSpan UnwindWait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Working copies, kept beside the runs rather than inside them. Releasing one needs details
    /// — which shared clone it hangs off — that nobody looking at a run should have to see.
    /// </summary>
    private readonly ConcurrentDictionary<string, Workspace> _workspaces =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Runs being answered, cancelled, retried, resumed, merged or discarded right now.
    /// </summary>
    /// <remarks>
    /// A set rather than a count, because one writer at a time is the whole rule. The entry goes as
    /// soon as the act is done, so a retry after a refused one is not blocked by the one before it.
    /// </remarks>
    private readonly ConcurrentDictionary<string, byte> _writing =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Steps outlive the web request that asked for them, so they must not be cancelled when it
    /// ends. They are cancelled when the application stops, or when a person cancels their run
    /// through the run's own <see cref="Attempt"/>.
    /// </summary>
    private readonly CancellationTokenSource _stopping = new();

    /// <summary>The attempt each run under way in this process is making, by run id.</summary>
    private readonly ConcurrentDictionary<string, Attempt> _attempts =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Read through <see cref="PassesUnderWay"/>.</summary>
    private int _passes;

    /// <summary>
    /// Taken by whatever decides whether a run starts or waits, so two decisions cannot both take
    /// the last place and a new run cannot jump one that is waiting. Nothing inside it awaits.
    /// </summary>
    private readonly object _queue = new();

    /// <summary>
    /// Listens for the limit changing, so raising it starts the runs that were waiting. Made on the
    /// first need, under <see cref="_queue"/>, and disposed with the coordinator.
    /// </summary>
    private IDisposable? _limitChanged;

    private readonly DraftPullRequestUpkeep _draftPullRequests = new(
        runs, commits, pullRequests, pullRequestWords, loggerFactory.CreateLogger<DraftPullRequestUpkeep>());

    private readonly StepMoveRecording _stepMoves =
        new(runs, events, loggerFactory.CreateLogger<StepMoveRecording>());

    private readonly SilenceWatchLoop _silenceLoop =
        new(runs, events, power, time, loggerFactory.CreateLogger<SilenceWatchLoop>());

    private readonly UnownedFolderSweep _sweep =
        new(runs, workspaces, loggerFactory.CreateLogger<UnownedFolderSweep>());

    private readonly PublishedWorkUndo _publishedWork = new(
        runs, pullRequests, branches, board, loggerFactory.CreateLogger<PublishedWorkUndo>());

    private readonly RetryCommits _retryCommits = new(commits, baseMerge);

    private readonly LoopDecisionLog _loopLog = new(loggerFactory.CreateLogger<LoopDecisionLog>());

    /// <summary>
    /// How many runs may hold a place at once. A limit below 1 read from the file counts as 1: with
    /// none, no run would ever start.
    /// </summary>
    private int RunsAtOnce => Math.Max(1, runOptions.CurrentValue.RunsAtOnce);

    /// <summary>
    /// One attempt at a run while it is under way in this process: its own cancellation source, the
    /// background work it is doing, and whether a person is cancelling it.
    /// </summary>
    /// <remarks>
    /// The source is linked to <see cref="_stopping"/>, so the tool stopping still reaches every
    /// run while a cancel reaches only its own. The token is read once, here, and handed on as a
    /// value, because a run still unwinding reads it and a disposed source's token throws (#160).
    /// <see cref="Cancelling"/> and <see cref="Settled"/> change only under a lock on the attempt.
    /// </remarks>
    private sealed class Attempt
    {
        public Attempt(CancellationToken stopping)
        {
            Source = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            Token = Source.Token;
        }

        public CancellationTokenSource Source { get; }

        public CancellationToken Token { get; }

        /// <summary>The run's background work, or a finished task when it is waiting for a person.</summary>
        public Task Work { get; set; } = Task.CompletedTask;

        /// <summary>A person is cancelling this attempt, so landing must not start.</summary>
        public bool Cancelling { get; set; }

        /// <summary>The attempt is over and its source disposed, so nothing may cancel it now.</summary>
        public bool Settled { get; set; }
    }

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

        Run queued;

        lock (_queue)
        {
            var stored = runs.All();

            // A run already waiting counts even when there is room: it asked first, and a new run
            // never jumps the queue. A held queue starts nothing, whatever room there is.
            if (HoldingRuns(stored).Count == 0 && !stored.Any(IsQueued) && PlacesTaken(stored) < RunsAtOnce)
            {
                // Stored with every step waiting; the store starts Prepare in the same write, so a
                // run is never briefly shown as idle before its first step is picked up.
                var started = runs.Add(run);

                logger.LogInformation(
                    "Run {RunId} started for {Repository} card {Card}",
                    started.Id, started.Repository, started.CardNumber?.ToString() ?? "(draft)");

                var attempt = _attempts[started.Id] = new Attempt(_stopping.Token);

                Launch(started.Id, attempt, () => WorkAsync(started.Id, attempt));

                return started;
            }

            WatchLimit();

            queued = runs.Add(run, start: false);

            logger.LogInformation("Run {RunId} waits to start.", queued.Id);
        }

        // The queue is offered its room again on every run that joins it, so one earlier offer that
        // failed or skipped a run cannot leave runs waiting beside free places until a run ends.
        StartWaitingRuns();

        return runs.Find(queued.Id) ?? queued;
    }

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
    private void Launch(string runId, Attempt attempt, Func<Task> work)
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

                await FailUnrecordedAsync(runId, attempt, ex);
            }
            finally
            {
                Interlocked.Decrement(ref _passes);

                SettleIfEnded(runId, attempt);

                StartWaitingRuns();
            }
        });
    }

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
    private async Task FailUnrecordedAsync(string runId, Attempt attempt, Exception ex)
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

            await StopAsync(runId, position, $"The run failed between its steps: {ex.Message}");
        }
        catch (Exception recording)
        {
            logger.LogError(recording, "Run {RunId} failed, and its step could not be recorded either", runId);
        }
    }

    /// <summary>Whether a run is stored and has not been started: its Prepare has not begun.</summary>
    private static bool IsQueued(Run run) => run.State == RunState.Queued;

    /// <summary>Whether a run holds a place under the limit: it has started and not ended.</summary>
    private static bool HoldsAPlace(Run run) => !IsQueued(run) && !run.State.IsEnded();

    /// <summary>How many stored runs hold a place under the limit.</summary>
    private static int PlacesTaken(IReadOnlyList<Run> stored) => stored.Count(HoldsAPlace);

    /// <summary>The waiting runs in the order they will start: asked for first, started first.</summary>
    private static List<Run> QueuedOldestFirst(IReadOnlyList<Run> stored) =>
        [.. stored.Where(IsQueued).OrderBy(run => run.StartedAt).ThenBy(run => run.Id, StringComparer.Ordinal)];

    /// <summary>A step whose allowance ending is holding the queue.</summary>
    private sealed record Hold(string RunId, int StepId);

    /// <summary>
    /// The last move of an interrupted run, read once for the step and attempt that ended it.
    /// </summary>
    /// <remarks>
    /// An interrupted run makes no move until it is retried, which starts a new attempt, so the
    /// move read for one ending stays true for as long as that ending stands. Without this, every
    /// look at the queue would read the whole history of every interrupted run again.
    /// </remarks>
    private sealed record Ending(int Position, int Attempt, StepMove? Last);

    /// <summary>The interrupted runs' endings already read, by run id.</summary>
    private readonly ConcurrentDictionary<string, Ending> _endings =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The steps holding the queue: a run is interrupted, its last move says the allowance ran out,
    /// and no person has released the queue since that move.
    /// </summary>
    /// <remarks>
    /// Read from the run's last move rather than from its step, because the move is the record that
    /// the allowance, and not the tool stopping, ended it. A run retried or discarded stops being
    /// interrupted or stops existing, which is what ends its hold.
    /// </remarks>
    private List<Hold> HoldingRuns(IReadOnlyList<Run> stored)
    {
        var holds = new List<Hold>();
        var interrupted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var run in stored)
        {
            if (run.State != RunState.Interrupted || run.CurrentPosition is not { } position)
            {
                continue;
            }

            interrupted.Add(run.Id);

            var attempt = run.Steps[position].Attempt;

            if (!_endings.TryGetValue(run.Id, out var ending)
                || ending.Position != position
                || ending.Attempt != attempt)
            {
                var moves = runs.Moves(run.Id);

                ending = _endings[run.Id] = new Ending(position, attempt, moves.Count == 0 ? null : moves[^1]);
            }

            if (ending.Last is not { Event: StepEvent.RunOutOfAllowance } last)
            {
                continue;
            }

            // A hold on a step no longer in the list could never be released, and would stop the queue for good.
            if (PositionOf(run, last.StepId) is not { } heldAt)
            {
                continue;
            }

            if (run.Steps[heldAt].QueueReleasedAt is not { } released || released < last.MovedAt)
            {
                holds.Add(new Hold(run.Id, last.StepId));
            }
        }

        // A run retried or discarded since is no longer interrupted, and its ending is forgotten.
        foreach (var id in _endings.Keys)
        {
            if (!interrupted.Contains(id))
            {
                _endings.TryRemove(id, out _);
            }
        }

        return holds;
    }

    /// <summary>Listens for the limit changing, once. Called with <see cref="_queue"/> held.</summary>
    private void WatchLimit() => _limitChanged ??= runOptions.OnChange(_ => StartWaitingRuns());

    /// <summary>
    /// Starts the waiting runs there is room for, the longest-waiting first.
    /// </summary>
    /// <remarks>
    /// Asked whenever room may have appeared or a hold may have ended: a pass ending, a cancel, a
    /// release, a discard, the visit after a restart, a retry, a resume, and the limit being raised.
    /// It never throws, because most of those are the tail of other work that must not fail for it.
    /// Each run is started under its <see cref="_writing"/> slot, so a cancel cannot land between
    /// the start and the launch; a run a person is cancelling is skipped, and the cancel decides its
    /// fate.
    /// </remarks>
    private void StartWaitingRuns()
    {
        try
        {
            lock (_queue)
            {
                if (_stopping.IsCancellationRequested)
                {
                    return;
                }

                WatchLimit();

                var stored = runs.All();

                if (HoldingRuns(stored).Count > 0)
                {
                    return;
                }

                // Counted once from the stored runs, then kept by hand: a run started below is
                // written as working, but the snapshot read above does not show it.
                var places = PlacesTaken(stored);

                foreach (var waiting in QueuedOldestFirst(stored))
                {
                    if (places >= RunsAtOnce)
                    {
                        break;
                    }

                    if (!_writing.TryAdd(waiting.Id, 0))
                    {
                        continue;
                    }

                    try
                    {
                        // Null when the run was discarded or cancelled since it was read.
                        if (_stepMoves.Moving(waiting.Id, PreparePosition, StepEvent.Start) is null)
                        {
                            continue;
                        }

                        var attempt = _attempts[waiting.Id] = new Attempt(_stopping.Token);

                        Launch(waiting.Id, attempt, () => WorkAsync(waiting.Id, attempt));

                        places++;

                        logger.LogInformation("Run {RunId} leaves the queue.", waiting.Id);
                    }
                    finally
                    {
                        _writing.TryRemove(waiting.Id, out _);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Runs waiting to start could not be looked at");
        }
    }

    /// <summary>
    /// How many runs have background work under way in this process. Nothing in the coordinator
    /// reads it to decide anything; it is for tests, to know when the background work has come to
    /// rest.
    /// </summary>
    public int PassesUnderWay => Volatile.Read(ref _passes);

    public RunQueue Queue()
    {
        var stored = runs.All();

        return new RunQueue
        {
            RunsAtOnce = RunsAtOnce,
            Working = PlacesTaken(stored),
            Held = HoldingRuns(stored).Count > 0,
            Waiting = [.. QueuedOldestFirst(stored).Select(run => run.Id)],
        };
    }

    public bool ReleaseQueue()
    {
        lock (_queue)
        {
            var holds = HoldingRuns(runs.All());

            if (holds.Count == 0)
            {
                return false;
            }

            var releasedAt = DateTimeOffset.UtcNow;

            foreach (var hold in holds)
            {
                runs.Update(hold.RunId, current =>
                    PositionOf(current, hold.StepId) is { } position
                        ? current.WithStep(position, step => step with { QueueReleasedAt = releasedAt })
                        : current);
            }
        }

        logger.LogInformation("The queue was released by a person.");

        StartWaitingRuns();

        return true;
    }

    /// <summary>The position of the step an identity names, or null when the run no longer holds it.</summary>
    private static int? PositionOf(Run run, int stepId)
    {
        for (var position = 0; position < run.Steps.Count; position++)
        {
            if (run.Steps[position].Id == stepId)
            {
                return position;
            }
        }

        return null;
    }

    /// <summary>
    /// The run's attempt in this process, made afresh when there is none: a run waiting at a
    /// person's step across a restart has lost the one it had.
    /// </summary>
    private Attempt AttemptFor(string runId) =>
        _attempts.GetOrAdd(runId, static (_, stopping) => new Attempt(stopping), _stopping.Token);

    /// <summary>
    /// Disposes an attempt's source once its work is at rest and the run has ended or gone.
    /// </summary>
    /// <remarks>
    /// Never in <see cref="Dispose"/>, and never while a cancel is under way, which settles the
    /// attempt itself. A run waiting at a person's step keeps its attempt, because the answer
    /// carries on under the same token and a cancel there still has to reach it.
    /// </remarks>
    private void SettleIfEnded(string runId, Attempt attempt)
    {
        lock (attempt)
        {
            if (attempt.Cancelling || attempt.Settled)
            {
                return;
            }

            if (runs.Find(runId) is { } run && !run.State.IsEnded())
            {
                return;
            }

            Settle(runId, attempt);
        }
    }

    /// <summary>Forgets an attempt and disposes its source. Called with the attempt's lock held.</summary>
    private void Settle(string runId, Attempt attempt)
    {
        attempt.Settled = true;
        _attempts.TryRemove(new KeyValuePair<string, Attempt>(runId, attempt));
        attempt.Source.Dispose();
    }

    /// <summary>
    /// Whether a person's cancel, rather than the tool stopping, is what cancelled a run's token.
    /// </summary>
    /// <remarks>
    /// Asked wherever a run's work gives up. A cancel records its own ending once the work is at
    /// rest, so the work records nothing; the tool stopping is not a decision about a run, and the
    /// work records the step it cut off as interrupted.
    /// </remarks>
    private bool PersonCancelled(CancellationToken token) =>
        token.IsCancellationRequested && !_stopping.IsCancellationRequested;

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
        if (!_writing.TryAdd(id, 0))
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
            _writing.TryRemove(id, out _);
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

        await UnwoundAsync(id, stopWaiting);

        if (IsStopping(id))
        {
            return DiscardRefused("This run is still stopping, so try again in a moment.");
        }

        if (undoPublished)
        {
            await _publishedWork.UndoPublishedAsync(run, _stopping.Token);

            // The undo was cut short, so the run is kept for a Discard after the restart to finish.
            if (_stopping.IsCancellationRequested)
            {
                return DiscardRefused("The tool is stopping, so the run is kept to be discarded once it starts again.");
            }
        }

        var workspace = _workspaces.TryRemove(id, out var held) ? held : RebuildWorkspace(run);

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
        if (_attempts.TryGetValue(id, out var attempt))
        {
            lock (attempt)
            {
                if (!attempt.Settled && !attempt.Cancelling && attempt.Work.IsCompleted)
                {
                    Settle(id, attempt);
                }
            }
        }

        // The run may have been the one holding the queue.
        StartWaitingRuns();

        return new DiscardResult { Succeeded = true, Detail = "The run was discarded." };
    }

    /// <summary>
    /// Whether an ended run's pass is still unwinding: its failure is recorded, but the draft is not
    /// yet closed nor the board told.
    /// </summary>
    private bool IsStopping(string id) => _attempts.TryGetValue(id, out var attempt) && !attempt.Work.IsCompleted;

    /// <summary>
    /// Waits for an ended run's pass to unwind, up to <see cref="UnwindWait"/>: a finished run still
    /// rebuilds its description after landing, and a Merge clicked then would otherwise be refused.
    /// </summary>
    private async Task UnwoundAsync(string id, CancellationToken stopWaiting)
    {
        if (!_attempts.TryGetValue(id, out var attempt) || attempt.Work.IsCompleted)
        {
            return;
        }

        using var either = CancellationTokenSource.CreateLinkedTokenSource(stopWaiting, _stopping.Token);

        try
        {
            // Never faults: Launch logs whatever the work let escape.
            await attempt.Work.WaitAsync(UnwindWait, time, either.Token);
        }
        catch (TimeoutException)
        {
            // Still unwinding, so the caller refuses as before.
        }
        catch (OperationCanceledException) when (either.IsCancellationRequested)
        {
            // Given up on, or the tool is stopping; the caller sees the pass still running.
        }
    }

    /// <summary>The one sentence a run that cannot be discarded is told, for the caller to hand on.</summary>
    private static DiscardResult DiscardRefused(string detail) => new() { Succeeded = false, Detail = detail };

    public async Task<AnswerResult?> AnswerAsync(string id, string words, DecideAnswer? answer = null)
    {
        // One writer per run. The window disables its box once an answer is sent, and this makes the
        // endpoint itself refuse a second answer that races the first, or a cancel, rather than
        // letting two commits and two continuations run over each other in one working copy.
        if (!_writing.TryAdd(id, 0))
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
                if (_stepMoves.Moving(id, position, StepEvent.Pause) is null)
                {
                    return runs.Find(id) is null
                        ? null
                        : Refused("The run had moved on and could not be paused.");
                }

                logger.LogInformation("Run {RunId} was paused at {Step}.", id, run.Steps[position].Name);

                return new AnswerResult { Succeeded = true, Detail = "The run was paused." };
            }

            var attempt = AttemptFor(id);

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
                recorded = _stepMoves.Moving(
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
                _loopLog.LogAfterAnswer(id, logged, decided);
            }

            // The answer is a step that wrote a commit, so the draft's account is one step stale
            // the moment it lands: rebuilt before the run carries on. Both happen after this
            // request returns — the rebuild asks GitHub, and what comes next is an agent's work —
            // so a person who sent an answer is not left holding a browser connection open.
            // A restart closed every transcript, and this answer's next pass would publish into one.
            events.Reopen(id);

            Launch(
                id,
                attempt,
                async () =>
                {
                    await _draftPullRequests.KeepPullRequestCurrentAsync(id, position, _stopping.Token);
                    await ContinueAsync(id, position + 1, attempt);
                });

            logger.LogInformation("Run {RunId} was answered at {Step}.", id, run.Steps[position].Name);

            return new AnswerResult { Succeeded = true, Detail = result.Detail };
        }
        finally
        {
            _writing.TryRemove(id, out _);
        }
    }

    public async Task<CancelResult?> CancelAsync(string id)
    {
        // The same one-writer slot an answer takes, so a cancel never races an answer being sealed
        // into the same working copy.
        if (!_writing.TryAdd(id, 0))
        {
            return runs.Find(id) is null ? null : CancelRefused("This run is already being answered or cancelled.");
        }

        try
        {
            return await CancelHeldAsync(id);
        }
        finally
        {
            _writing.TryRemove(id, out _);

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

        var attempt = AttemptFor(id);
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
                Settle(id, attempt);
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
                Settle(id, attempt);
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
                ? await _draftPullRequests.CloseUnrecordedAsync(run, cancelled, _stopping.Token)
                : await _draftPullRequests.CloseDraftAsync(run, cancelled, _stopping.Token);

            if (_stepMoves.Moving(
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
        if (!_writing.TryAdd(id, 0))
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

            if ((_workspaces.TryGetValue(id, out var held) ? held : RebuildWorkspace(run)) is null)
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
            if (_attempts.TryGetValue(id, out var resting) && !resting.Work.IsCompleted)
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
                    await _retryCommits.CommitLeftBehindAsync(run, position, step, directory, attempt, _stopping.Token);
                }

                if (wentBack)
                {
                    await _retryCommits.GoBackAsync(run, position, step, directory, name, attempt, _stopping.Token);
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
            if (_stepMoves.Moving(id, position, StepEvent.Retry, startCommit: head) is not { } moved)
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
                await _draftPullRequests.KeepPullRequestCurrentAsync(id, position - 1, _stopping.Token);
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

            var next = _attempts[id] = new Attempt(_stopping.Token);

            Launch(id, next, () => ContinueAsync(id, position, next));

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
            _writing.TryRemove(id, out _);
        }
    }

    public async Task<ResumeResult?> ResumeAsync(string id)
    {
        // The same one-writer slot an answer, a cancel and a retry take.
        if (!_writing.TryAdd(id, 0))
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
            if (_stepMoves.Moving(id, position, StepEvent.Resume) is null)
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
            _writing.TryRemove(id, out _);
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
        if (!_writing.TryAdd(id, 0))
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
            _writing.TryRemove(id, out _);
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
        await UnwoundAsync(id, stopWaiting);

        if (IsStopping(id))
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
    /// The handle to a run's working copy, rebuilt from what was stored when it was made.
    /// </summary>
    /// <remarks>
    /// Handles are held in memory, so a run started before the tool last restarted has none here,
    /// while its folder is still on disk. Null when the run never got a working copy — it failed
    /// at <c>prepare</c> — or when its stored repository name is unusable, which is logged: the
    /// run is still forgotten either way.
    /// </remarks>
    private Workspace? RebuildWorkspace(Run run)
    {
        if (run is not { Directory: { } directory, Branch: { } branch, BaseBranch: { } baseBranch, BaseCommit: { } baseCommit })
        {
            return null;
        }

        try
        {
            return workspaces.Rebuild(run.Repository, directory, branch, baseBranch, baseCommit, run.StartedAt);
        }
        catch (WorkspaceException ex)
        {
            logger.LogWarning(ex, "Could not rebuild the working copy for run {RunId}", run.Id);

            return null;
        }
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
            if (IsQueued(run))
            {
                continue;
            }

            if (run.CurrentPosition is { } position)
            {
                var step = run.Steps[position];

                if (step.State == RunStepState.Running
                    && step.Performer is RunPerformer.Tool or RunPerformer.Agent)
                {
                    _stepMoves.Moving(run.Id, position, StepEvent.Interrupt, "The tool was stopped before this step finished.");
                }
                else if (step.State == RunStepState.Waiting
                    && step.Performer is RunPerformer.Tool or RunPerformer.Agent)
                {
                    _stepMoves.Moving(run.Id, position, StepEvent.Interrupt, "The tool stopped before this step began.");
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

        await _sweep.SweepUnownedAsync(cancellationToken);

        StartWaitingRuns();
    }

    /// <summary>
    /// A newly started run: a working copy first, then its steps.
    /// </summary>
    /// <remarks>
    /// One background task rather than one per step, because the steps are strictly sequential — each one
    /// is handed what the last one produced — and because a run that is abandoned halfway needs
    /// exactly one thing to stop.
    /// </remarks>
    private async Task WorkAsync(string runId, Attempt attempt)
    {
        if (runs.Find(runId) is { } starting)
        {
            // Before the copy rather than after it. Somebody watching the project board should see
            // the card taken the moment the tool takes it, not minutes later when a first clone of
            // a large repository has finally finished.
            await reporter.ReportAsync(starting, RunMoment.Started, _stopping.Token);
        }

        if (!await PrepareAsync(runId))
        {
            return;
        }

        await ContinueAsync(runId, PreparePosition + 1, attempt);
    }

    /// <summary>
    /// Walks a run's steps from a position, then lands.
    /// </summary>
    /// <remarks>
    /// The one path from a working copy to a pull request: a run started fresh and a run carried on
    /// after a person's answer both come through here, so the two cannot drift apart. Reading the
    /// card again rather than keeping a brief in memory is what makes that true across a restart.
    /// </remarks>
    private async Task ContinueAsync(string runId, int from, Attempt attempt)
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
        catch (Exception) when (PersonCancelled(attempt.Token))
        {
            // The cancel records the step this was about to take.
            return;
        }
        catch (Exception) when (_stopping.IsCancellationRequested)
        {
            // The tool stopping, not an unreadable card (STEP_MOVES_SPEC.md §4, C3). The brief is
            // built after every loop has added its steps, so this is the step the run would really
            // have taken next.
            logger.LogInformation("Run {RunId} stopped with the tool while its brief was built.", runId);

            await InterruptBeforeAsync(runId, from);

            return;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} could not read its card", runId);

            // Charged to the step the run was about to take, which is the one that reads the card.
            await StopAsync(runId, from, $"The card could not be read: {ex.Message}");

            return;
        }

        await RunStepsAsync(runId, from, brief, attempt);
    }

    /// <summary>
    /// Records the tool stopping before a step began: a tool's or an agent's step is interrupted,
    /// and a person's step is marked reached, exactly as walking to it would have, so it can be
    /// answered after the restart.
    /// </summary>
    private async Task InterruptBeforeAsync(string runId, int position)
    {
        if (runs.Find(runId) is not { } run || position >= run.Steps.Count)
        {
            return;
        }

        if (run.Steps[position].Performer == RunPerformer.Person)
        {
            runs.Update(runId, current => current.Waiting(position));

            return;
        }

        await StopAsync(runId, position, "The tool stopped before this step began.", @event: StepEvent.Interrupt);
    }

    /// <summary>
    /// The agent's and the person's steps, in order, then landing.
    /// </summary>
    /// <remarks>
    /// A person's step is where the run stops: the step is left waiting and the run idle, and
    /// nothing here picks it up again — only <see cref="AnswerAsync"/> does that, and a machine
    /// never answers its own gate.
    /// <para>
    /// A person's cancel is the other thing that stops it. A step whose agent it ended records
    /// nothing; one whose agent had finished records its result, and the run stops before the next.
    /// The cancel records the rest once this has come to rest.
    /// </para>
    /// </remarks>
    private async Task RunStepsAsync(string runId, int from, TaskBrief brief, Attempt attempt)
    {
        var run = runs.Find(runId);

        if (run is null)
        {
            return;
        }

        // Every step between the first, prepare, and the last, land, is decided by its kind. The
        // loops insert steps after the one that just ran (ADR-008), so the end of the list
        // is read from the run as it stands after each step, never from the list it started with.
        var position = from;

        while (position < run.Steps.Count)
        {
            if (PersonCancelled(attempt.Token))
            {
                return;
            }

            // Land is the last step. The base branch is tried before it is reached: a conflict
            // inserts a Resolve at this very position, and the walk carries on from it; otherwise
            // the run lands.
            if (position == run.Steps.Count - 1)
            {
                if (!await LandOrResolveAsync(runId, run, attempt))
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

                runs.Update(runId, current => current.Waiting(position));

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
                var startCommit = await StartingPointAsync(run, attempt);

                // The read is the one wait between the check above and the start, so a cancel that
                // arrived during it still lands on this step before it began.
                if (PersonCancelled(attempt.Token))
                {
                    return;
                }

                // So does the tool stopping, which also cut the read short. Starting the step anyway
                // would record it with no starting point, and nothing could retry it from one.
                if (_stopping.IsCancellationRequested)
                {
                    logger.LogInformation(
                        "Run {RunId} stopped with the tool before {Step} began.", runId, run.Steps[position].Name);

                    await InterruptBeforeAsync(runId, position);

                    return;
                }

                // Null when the run was discarded mid-run, and there is nothing left to report into,
                // or when the move was refused, which is logged.
                if (_stepMoves.Moving(runId, position, StepEvent.Start, startCommit: startCommit) is not { } started)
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
                await StopAsync(runId, position, $"This tool cannot run a step of kind {step.Kind} yet.");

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

            var watching = _silenceLoop.WatchSilenceAsync(runId, position, noteMinutes, watch, silenced, until.Token);

            AgentStepResult result;

            try
            {
                try
                {
                    result = await steps.RunAsync(current, position, brief, silenced.Token, _stopping.Token);
                }
                finally
                {
                    // Before the step's ending is recorded, or a poll could write over its sentence.
                    await until.CancelAsync();

                    await watching;
                }
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                await StopAsync(
                    runId,
                    position,
                    "The application stopped before the step finished.",
                    @event: StepEvent.Interrupt,
                    slept: power.Read().SleptSince(asleep));

                return;
            }
            catch (Exception) when (watch.Stopped)
            {
                await StopAsync(
                    runId,
                    position,
                    $"No word from the agent for {SilenceWatchLoop.Minutes(stopMinutes)}, so this step was stopped.",
                    @event: StepEvent.Interrupt,
                    slept: power.Read().SleptSince(asleep));

                return;
            }
            catch (Exception) when (PersonCancelled(attempt.Token))
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Run {RunId} failed during {Step}", runId, step.Name);

                await StopAsync(
                    runId,
                    position,
                    $"The {Name(step)} step could not be run: {ex.Message}",
                    slept: power.Read().SleptSince(asleep));

                return;
            }

            if (watch.Stopped)
            {
                await StopAsync(
                    runId,
                    position,
                    $"No word from the agent for {SilenceWatchLoop.Minutes(stopMinutes)}, so this step was stopped.",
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

                await StopAsync(
                    runId,
                    position,
                    result.Detail,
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
                ended = _stepMoves.Moving(
                    runId,
                    position,
                    decision.EndsAsFixRequested ? StepEvent.RequestFix : StepEvent.Finish,
                    (decision.SentenceAdded is { } sentence ? $"{result.Detail} {sentence}" : result.Detail)
                        + SleepClause(power.Read().SleptSince(asleep)),
                    otherChanges: run =>
                    {
                        var recorded = run.Recording(
                            position, result.Commit, result.SessionId, result.RanWith, result.CheckVerdict,
                            result.FilesCommittedApart);

                        return decision.Change is { } change ? recorded.Applying(change) : recorded;
                    });
            }
            catch (InvalidOperationException ex)
            {
                // One write, so a change that no longer fits the list leaves the step running.
                // Recording the ending alone stops the run rather than leaving it for the next
                // start to guess at (#194, #268).
                logger.LogError(
                    ex, "Run {RunId} could not write {Step}'s ending with its loop's change", runId, step.Name);

                await StopAsync(
                    runId,
                    position,
                    $"{result.Detail} The run's list changed while it worked, so what follows could "
                        + "not be written.",
                    result.Commit,
                    result.SessionId,
                    result.RanWith,
                    slept: power.Read().SleptSince(asleep),
                    alsoChanging: run => run.Recording(position, null, null, checkVerdict: result.CheckVerdict),
                    filesCommittedApart: result.FilesCommittedApart);

                return;
            }

            if (ended is null)
            {
                return;
            }

            if (decision.Change is not null)
            {
                _loopLog.LogAfterStep(runId, step, decision);
            }

            // After the write: a review that ends the run has its findings in the pull request's
            // description already, and an open draft shows the failing Check or the pause before the
            // run stops on it (#195).
            await _draftPullRequests.KeepPullRequestCurrentAsync(runId, position, _stopping.Token);

            // A decision is reached only once the pull request shows why the run stopped, so a person
            // cannot answer it while the update is still running (#194).
            if (decision.Change is { AddsADecision: true } reached)
            {
                runs.Update(runId, current => current.Waiting(reached.InsertAfterPosition + 1));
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
    private async Task<bool> LandOrResolveAsync(string runId, Run run, Attempt attempt)
    {
        var land = run.Steps.Count - 1;

        // Every path reaches Land waiting, a retried one included (#270). One that did not would
        // have its Start refused and sit running where no cancel reaches it, so it fails, said.
        if (run.Steps[land].State != RunStepState.Waiting)
        {
            await StopAsync(
                runId,
                land,
                $"Land was {run.Steps[land].State} when the run reached it, not waiting, so nothing was "
                    + "published. Retry it to try again.");

            return false;
        }

        // A Land the person continued without resolution runs without a trial.
        if (!LoopRules.TriesBeforeLand(run))
        {
            await LandAsync(runId, attempt);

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

            await StopAsync(
                runId,
                land,
                $"Whether this branch conflicts with {run.BaseBranch} could not be checked, so "
                    + $"nothing was published. {ex.Explanation}");

            return false;
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // The tool stopping cut the trial short. Recording the Land as interrupted here keeps the
            // run retryable, exactly as the stop just before Land does when there is no trial.
            logger.LogInformation("Run {RunId} stopped with the tool while it checked its branch.", runId);

            await InterruptBeforeAsync(runId, land);

            return false;
        }
        catch (Exception) when (PersonCancelled(attempt.Token))
        {
            return false;
        }

        var decision = LoopRules.AfterTrial(run, conflicted);

        if (decision.Change is not { } change)
        {
            await LandAsync(runId, attempt);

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

            await StopAsync(
                runId,
                land,
                "The run's list changed while its branch was checked against "
                    + $"{run.BaseBranch}, so what follows could not be written. Nothing was published.");

            return false;
        }

        // The outside world catches up after the write, so a person waiting at the decision reads
        // its reason in the pull request's account of the run (#194, #268).
        await _draftPullRequests.KeepPullRequestCurrentAsync(runId, change.InsertAfterPosition, _stopping.Token);

        // A decision is reached only once the pull request shows why the run stopped, so a person
        // cannot answer it while the update is still running (#194).
        if (change.AddsADecision)
        {
            runs.Update(runId, current => current.Waiting(change.InsertAfterPosition + 1));
        }

        if (decision.Outcome == LoopOutcome.Again)
        {
            logger.LogInformation(
                "Run {RunId} resolves its conflict with {Base} before landing.", runId, run.BaseBranch);

            return true;
        }

        logger.LogInformation("Run {RunId} decides at a Decide step after {Position}.", runId, change.InsertAfterPosition);

        return false;
    }

    /// <summary>
    /// The <c>land</c> step: pushes the branch and opens the pull request.
    /// </summary>
    /// <remarks>
    /// Reached only when every step before it succeeded, because a failure returns out of the run
    /// before this. Landing checks that for itself as well — it is the one step that makes work
    /// public, so it does not take its caller's word for whether it should.
    /// </remarks>
    private async Task LandAsync(string runId, Attempt attempt)
    {
        if (runs.Find(runId) is not { } walked)
        {
            // Discarded while the agent steps were running. Nothing left to publish or report to.
            return;
        }

        var land = walked.Steps.Count - 1;

        // Read before the lock, since nothing may be awaited inside one.
        var startCommit = await StartingPointAsync(walked, attempt);

        // The tool stopping cut the read short, and landing is left to begin after the restart.
        if (_stopping.IsCancellationRequested)
        {
            logger.LogInformation("Run {RunId} stopped with the tool before it landed.", runId);

            await InterruptBeforeAsync(runId, land);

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

            if (_stepMoves.Moving(runId, land, StepEvent.Start, startCommit: startCommit) is { } started)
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
            result = await landing.RunAsync(finished, attempt.Token);
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            await StopAsync(
                runId, land, "The application stopped before the work could be published.", @event: StepEvent.Interrupt);

            return;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} failed while landing", runId);

            await StopAsync(runId, land, $"The work could not be published: {ex.Message}");

            return;
        }

        if (!result.Succeeded)
        {
            logger.LogInformation("Run {RunId} could not land: {Detail}", runId, result.Detail);

            // A pull request landing found but could not finish is saved with the ending, or the
            // board loses its link and Discard cannot close it (#194).
            await StopAsync(
                runId,
                land,
                result.Detail,
                alsoChanging: result.PullRequestNumber is { } adopted
                    ? run => run with { PullRequestNumber = adopted, PullRequestUrl = result.PullRequestUrl }
                    : null);

            return;
        }

        var landCommit = await LandedAtAsync(finished);

        var landed = _stepMoves.Moving(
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
            await _draftPullRequests.RefreshDescriptionAsync(landed, number, _stopping.Token);

            await reporter.ReportAsync(landed, RunMoment.PullRequestOpened, attempt.Token);
        }

        logger.LogInformation("Run {RunId} finished. {Detail}", runId, result.Detail);

        // The run is over. A tab still watching its transcript needs to be told so, rather than
        // sit open waiting for a live tail that will now never arrive.
        events.Close(runId);
    }

    /// <summary>
    /// The <c>prepare</c> step: a fresh copy of the repository, on a branch of its own.
    /// </summary>
    /// <returns>Whether the run should carry on.</returns>
    private async Task<bool> PrepareAsync(string runId)
    {
        try
        {
            var current = runs.Find(runId);

            if (current is null)
            {
                // Discarded while the step was queued. Nothing to prepare, nowhere to report to.
                return false;
            }

            var workspace = await workspaces.CreateAsync(
                new WorkspaceRequest
                {
                    Repository = current.Repository,
                    CardNumber = current.CardNumber,
                    CardTitle = current.CardTitle,
                },
                _stopping.Token);

            _workspaces[runId] = workspace;

            // Null when the run was discarded while it copied, or the move was refused, which is logged.
            return _stepMoves.Moving(
                runId,
                PreparePosition,
                StepEvent.Finish,
                $"Copied the repository and cut {workspace.Branch} from {workspace.BaseBranch} "
                + $"at {workspace.BaseCommit[..7]}.",
                otherChanges: run => run with
                {
                    Branch = workspace.Branch,
                    Directory = workspace.Directory,
                    BaseBranch = workspace.BaseBranch,
                    BaseCommit = workspace.BaseCommit,
                }) is not null;
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            await StopAsync(
                runId, PreparePosition, "The application stopped before the copy finished.", @event: StepEvent.Interrupt);
        }
        catch (GitCommandException ex)
        {
            // Its Explanation, not its Message. The message is the command line and git's own
            // words; the explanation is the sentence written for whoever is looking at the board,
            // which is the only audience a failed step has.
            logger.LogWarning(ex, "Run {RunId} could not be prepared", runId);

            await StopAsync(runId, PreparePosition, ex.Explanation);
        }
        catch (WorkspaceException ex)
        {
            // This one is written as a sentence to begin with, because it is only ever raised for
            // a request that was wrong before anything was attempted.
            logger.LogWarning(ex, "Run {RunId} could not be prepared", runId);

            await StopAsync(runId, PreparePosition, ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} could not be prepared", runId);

            await StopAsync(runId, PreparePosition, $"Preparing the working copy failed: {ex.Message}");
        }

        return false;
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
    /// machine switching off is not the run failing, as <see cref="EndInterruptedRunsAsync"/> also
    /// holds. <see cref="DraftPullRequestUpkeep.CloseDraftIfAnyAsync"/> leaves the draft open for any event but
    /// <see cref="StepEvent.Fail"/>.
    /// </remarks>
    private async Task StopAsync(
        string runId,
        int position,
        string detail,
        string? commit = null,
        string? sessionId = null,
        StepRanWith? ranWith = null,
        StepEvent @event = StepEvent.Fail,
        TimeSpan slept = default,
        Func<Run, Run>? alsoChanging = null,
        IReadOnlyList<string>? filesCommittedApart = null)
    {
        try
        {
            detail = await _draftPullRequests.CloseDraftIfAnyAsync(runId, position, detail, @event, _stopping.Token) + SleepClause(slept);

            var stopped = _stepMoves.Moving(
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
            // Not at landing, as with the close, nor while stopping, when it could only be cancelled.
            if (stopped.PullRequestNumber is { } number
                && position < stopped.Steps.Count - 1
                && !_stopping.IsCancellationRequested)
            {
                await _draftPullRequests.RefreshDescriptionAsync(stopped, number, _stopping.Token);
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
            if (_stopping.IsCancellationRequested)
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

            await reporter.ReportAsync(stopped, RunMoment.Failed, _stopping.Token);
        }
        finally
        {
            // Every path that ends a run passes through here or through the successful landing, so
            // this is the one place a run that ends early closes the transcript out — whatever
            // happened on the way, or a watching tab waits forever for an end that never arrives.
            events.Close(runId);
        }
    }

    /// <summary>
    /// The sentence a step's ending carries when the machine slept during it, so the step's time
    /// does not read as a slow agent. Empty under a minute, because that is shorter than any sleep
    /// a person would have noticed.
    /// </summary>
    private static string SleepClause(TimeSpan slept)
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

    /// <summary>
    /// The commit the run's working copy stands at, recorded as a step's starting point when it
    /// starts (<c>STEP_MOVES_SPEC.md</c> §3), or null when it cannot be read.
    /// </summary>
    /// <remarks>
    /// Never throws: a failed read must not fail a step it would not have failed before, and a
    /// cancel or a shutdown during it is met by the caller, which then never starts the step.
    /// </remarks>
    private async Task<string?> StartingPointAsync(Run run, Attempt attempt)
    {
        if (run.Directory is not { Length: > 0 } directory)
        {
            logger.LogWarning("Run {RunId} has no working copy to read a starting point from", run.Id);

            return null;
        }

        try
        {
            return await commits.HeadAsync(directory, attempt.Token);
        }
        catch (Exception) when (attempt.Token.IsCancellationRequested)
        {
            // A cancel or the tool stopping, which the caller meets next; no fault in the copy.
            return null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not read its working copy's commit to start from", run.Id);

            return null;
        }
    }

    /// <summary>
    /// The commit the working copy stands at once landing has published, recorded on Land's
    /// ending (<c>STEP_MOVES_SPEC.md</c> §3), or null when it cannot be read.
    /// </summary>
    /// <remarks>
    /// Asked of the working copy rather than taken from anything landing returned, because landing
    /// itself does not always push — a run that changed nothing does not, and by the time it does
    /// the branch is usually already at this commit from the last step's own push.
    /// <para>
    /// Never throws, and never cut short by the tool stopping: the work is already public, and a
    /// read that failed now would leave Land running with its pull request unrecorded.
    /// </para>
    /// </remarks>
    private async Task<string?> LandedAtAsync(Run run)
    {
        if (run.Directory is not { Length: > 0 } directory)
        {
            return null;
        }

        try
        {
            return await commits.HeadAsync(directory, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not read the commit it landed at", run.Id);

            return null;
        }
    }

    internal static string Name(RunStep step) => step.Name.ToLowerInvariant();

    public void Dispose()
    {
        // Cancelled and deliberately never disposed. A run mid-step unwinds after this returns and
        // still reads _stopping.Token on its way out, which throws on a disposed source (#160). A
        // source with no timer and no linked tokens holds nothing that needs freeing. No run's own
        // source is disposed here either, for the same reason: each goes once its work is at rest.
        _limitChanged?.Dispose();
        _stopping.Cancel();
    }
}
