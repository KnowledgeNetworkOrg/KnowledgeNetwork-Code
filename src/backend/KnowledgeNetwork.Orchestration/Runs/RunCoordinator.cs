using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Runs;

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
    /// Refused until the run has come to rest (#89). Takes no caller token, for the reason
    /// <see cref="MergeAsync"/> takes none: a browser hanging up mid-undo must not leave the run
    /// forgotten with its pull request still open.
    /// </remarks>
    /// <returns>Null if there is no such run; otherwise whether it was discarded.</returns>
    Task<DiscardResult?> DiscardAsync(string id);

    /// <summary>
    /// Answers a run waiting at a person's step: writes the words into that step's file, commits
    /// and pushes it, and carries the run on from there.
    /// </summary>
    /// <remarks>
    /// The only way a waiting run moves, and the machine never answers its own gate. The answer is
    /// sealed before anything else happens, so an answer that could not be sealed leaves the run
    /// waiting rather than half moved. At a Decide pause the answer names which of the three it was
    /// — continue, accept, or stop — rather than leaving the coordinator to read the words back.
    /// </remarks>
    /// <returns>Null if there is no such run; otherwise whether the answer was taken.</returns>
    Task<AnswerResult?> AnswerAsync(string id, string words, DecideAnswer? answer = null);

    /// <summary>
    /// Cancels a run that is working, or waiting at a person's step: ends its agent now, and
    /// commits and pushes what the agent left.
    /// </summary>
    /// <remarks>
    /// A cancel ends the attempt, not the run: the working copy and the branch are kept and no pull
    /// request is opened, so a later resume (#74) has everything it needs. A run that has ended is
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
    /// Resumes an ended run: the same run, working copy and branch, carrying on from the step that
    /// ended it, which starts again from its recorded starting point as a fresh agent session.
    /// </summary>
    /// <remarks>
    /// What the ended attempt did is never thrown away: it is already on the branch, or is
    /// committed and pushed first. A failed, an interrupted and a cancelled run resume the same
    /// way; a person's step goes back to waiting and is answered again. A run that has not ended,
    /// a finished run, and a run whose working copy is gone are refused with a sentence. The
    /// agent's session is not resumed, and nothing is ever reset or force-pushed (<c>ADR-003</c>
    /// rules 2–4; <c>STEP_MOVES_SPEC.md</c> §5).
    /// </remarks>
    /// <returns>Null if there is no such run; otherwise whether the run was resumed.</returns>
    Task<ResumeResult?> ResumeAsync(string id);

    /// <summary>The runs waiting to start, how many are under way, and whether the queue is held.</summary>
    RunQueue Queue();

    /// <summary>
    /// Releases a queue that a run's allowance ending is holding, and starts the waiting runs there
    /// is room for.
    /// </summary>
    /// <remarks>
    /// Only a person does this. The allowance event carries no reset time, so the tool cannot tell
    /// when starting runs would work again. The step that held the queue is marked, so the same run
    /// running out again after a resume holds it again.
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
    /// <returns>Null if there is no such run.</returns>
    /// <exception cref="GitHubCliException">GitHub refused the merge.</exception>
    Task<MergeResult?> MergeAsync(string id);

    /// <summary>
    /// Visits every stored run once, meant to be called right after the tool starts.
    /// </summary>
    /// <remarks>
    /// No run survives a restart live — the agent process, this coordinator's background task and
    /// the narration are all gone with the process that made them. A run left with a step
    /// <c>Running</c> is ended where it stood rather than shown as working forever.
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
    IOptionsMonitor<RunOptions> runOptions,
    ILogger<RunCoordinator> logger) : IRunCoordinator, IDisposable
{
    /// <summary>Prepare is always the first step; ADR-004 fixes it there, as it fixes land last.</summary>
    private const int PreparePosition = 0;

    /// <summary>
    /// The label the review loop gives its pause: an approve-kind step, performed by a person, so
    /// there is no new step kind — just as a Fix is an Edit named Fix. Nothing recognises the pause
    /// by this name: a pause is an Approve step whose <see cref="RunStep.Origin"/> is not
    /// <see cref="RunStepOrigin.Workflow"/>.
    /// </summary>
    private const string DecideName = "Decide";

    /// <summary>
    /// Working copies, kept beside the runs rather than inside them. Releasing one needs details
    /// — which shared clone it hangs off — that nobody looking at a run should have to see.
    /// </summary>
    private readonly ConcurrentDictionary<string, Workspace> _workspaces =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Runs being answered, cancelled, resumed, merged or discarded right now.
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

    /// <summary>
    /// The runs that hold a slot: a pass of each is under way. A run waiting at a person's step, a
    /// queued run and an ended run hold none.
    /// </summary>
    /// <remarks>
    /// A set of ids, not a count. A pass is Prepare, the agent steps, the gaps between them and Land
    /// (#200), so a run holds its slot from <see cref="Launch"/> until that work has come to rest.
    /// Each slot carries the pass that took it, and only that pass gives it up: an answer can launch
    /// a new pass while the one that reached the person's step is still unwinding, and the old
    /// pass ending must not free the new one's slot.
    /// </remarks>
    private readonly ConcurrentDictionary<string, object> _slots =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Taken by whatever decides whether a run starts or waits, so two decisions cannot both take
    /// the last slot and a new run cannot jump one that is waiting. Nothing inside it awaits.
    /// </summary>
    private readonly object _queue = new();

    /// <summary>
    /// Listens for the limit changing, so raising it starts the runs that were waiting. Made on the
    /// first need, under <see cref="_queue"/>, and disposed with the coordinator.
    /// </summary>
    private IDisposable? _limitChanged;

    /// <summary>
    /// How many runs may be under way at once. A limit below 1 read from the file counts as 1: with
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

    /// <summary>
    /// The most models a refusal names. opencode can offer hundreds, and a sentence that lists them
    /// all is no longer one a person reads.
    /// </summary>
    private const int ModelsNamed = 8;

    public async Task<Run> StartAsync(StartRunRequest request, CancellationToken cancellationToken = default)
    {
        var list = workflows.Steps();

        if (Unrunnable(list) is { } refusal)
        {
            throw new ArgumentException(refusal);
        }

        var agent = Named(request.Agent) ?? "claude";
        var reviewer = Named(request.Reviewer);

        // A step may name its own agent (ADR-006), and that name must be one this tool can run
        // before a run exists, in the same sentence as the run's own. A step that names none is
        // not an error: the choice made at start is stamped on it below.
        var stepAgents = list.Select(step => Named(step.Agent)).OfType<string>().ToList();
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

        var writing = Chosen(agent, Named(request.Model), listed);
        var reviewing = Chosen(
            reviewer ?? OtherThan(writing.Agent, listed), Named(request.ReviewerModel), listed);

        // A step that names its own agent keeps its model unchecked: that is the workflow's
        // configuration, and #162 does not second-guess a configured one. Its agent still has to be
        // able to run at all.
        foreach (var name in stepAgents)
        {
            Available(name, listed);
        }

        // A step that names only a model takes its agent from the choice above, so nobody ever
        // configured that pairing: it is judged like a model chosen at start, and stored as that
        // agent spells it. Stamped here, before a run exists, because a refusal comes from it.
        var steps = list.Select(step => Stamped(step, writing, reviewing, reviewer, listed)).ToList();

        // A card run again while an earlier run of it is still on the board sits where that run
        // moved it, so the column Discard puts it back in is the earliest run's — even if the
        // person moved the card by hand in between.
        var startedFrom = runs.All()
            .Where(other => request.ItemId is { Length: > 0 } && other.ItemId == request.ItemId)
            .OrderBy(other => other.StartedAt)
            .Select(other => other.StartedFromStatus)
            .FirstOrDefault(status => status is not null)
            ?? request.StartedFromStatus;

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
            Steps = Workflow.NewSteps(steps),
        };

        Run queued;

        lock (_queue)
        {
            var stored = runs.All();

            // A run already waiting counts even when there is room: it asked first, and a new run
            // never jumps the queue. A held queue starts nothing, whatever room there is.
            if (HoldingRuns(stored).Count == 0 && !stored.Any(IsQueued) && _slots.Count < RunsAtOnce)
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
        // failed or skipped a run cannot leave runs waiting beside free slots until a run ends.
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
    /// C3), and after an answer it applies a pause's choice before anything else. A task cancelled
    /// before it began would skip both.
    /// <para>
    /// The run holds a slot from here until the work is at rest, whatever the limit says: an answer
    /// and a resume are a person's own action and never queue (#200). When the work ends, the slot
    /// goes and the next waiting run is offered it.
    /// </para>
    /// </remarks>
    private void Launch(string runId, Attempt attempt, Func<Task> work)
    {
        var pass = new object();

        _slots[runId] = pass;

        attempt.Work = Task.Run(async () =>
        {
            try
            {
                await work();
            }
            catch (Exception ex)
            {
                // The work records its own failures on a step, so one that reaches here escaped the
                // bookkeeping itself, and left a step where it stood. Nothing else awaits this task
                // but a cancel, so it is said here rather than lost.
                logger.LogError(ex, "Run {RunId} ended its work with an error that no step recorded", runId);
            }
            finally
            {
                _slots.TryRemove(new KeyValuePair<string, object>(runId, pass));

                SettleIfEnded(runId, attempt);

                StartWaitingRuns();
            }
        });
    }

    /// <summary>Whether a run is stored and has not been started: its Prepare has not begun.</summary>
    private static bool IsQueued(Run run) => run.State == RunState.Queued;

    /// <summary>The waiting runs in the order they will start: asked for first, started first.</summary>
    private static List<Run> QueuedOldestFirst(IReadOnlyList<Run> stored) =>
        [.. stored.Where(IsQueued).OrderBy(run => run.StartedAt).ThenBy(run => run.Id, StringComparer.Ordinal)];

    /// <summary>A step whose allowance ending is holding the queue.</summary>
    private sealed record Hold(string RunId, int Position);

    /// <summary>
    /// The last move of an interrupted run, read once for the step and attempt that ended it.
    /// </summary>
    /// <remarks>
    /// An interrupted run makes no move until it is resumed, which starts a new attempt, so the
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
    /// the allowance, and not the tool stopping, ended it. A run resumed or discarded stops being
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

            if (run.Steps[last.Position].QueueReleasedAt is not { } released || released < last.MovedAt)
            {
                holds.Add(new Hold(run.Id, last.Position));
            }
        }

        // A run resumed or discarded since is no longer interrupted, and its ending is forgotten.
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
    /// Asked whenever room may have appeared or a hold may have ended: a pass ending, a release, a
    /// discard, the visit after a restart, a resume, and the limit being raised. It never throws,
    /// because most of those are the tail of other work that must not fail for it. Each run is
    /// started under its <see cref="_writing"/> slot, so a cancel cannot land between the start and
    /// the launch; a run a person is cancelling is skipped, and the cancel decides its fate.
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

                foreach (var waiting in QueuedOldestFirst(stored))
                {
                    if (_slots.Count >= RunsAtOnce)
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
                        if (Moving(waiting.Id, PreparePosition, StepEvent.Start) is null)
                        {
                            continue;
                        }

                        var attempt = _attempts[waiting.Id] = new Attempt(_stopping.Token);

                        Launch(waiting.Id, attempt, () => WorkAsync(waiting.Id, attempt));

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

    public RunQueue Queue()
    {
        var stored = runs.All();

        return new RunQueue
        {
            RunsAtOnce = RunsAtOnce,
            Working = _slots.Count,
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
                runs.Update(
                    hold.RunId,
                    current => current.WithStep(hold.Position, step => step with { QueueReleasedAt = releasedAt }));
            }
        }

        logger.LogInformation("The queue was released by a person.");

        StartWaitingRuns();

        return true;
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

    /// <summary>An agent and the model it runs with, as chosen when a run starts.</summary>
    private sealed record AgentChoice(string Agent, string? Model);

    /// <summary>A name as given, or null when it is blank and so means "not chosen".</summary>
    private static string? Named(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    /// <summary>
    /// The agent and model a run was asked for, with an omitted model taken as the agent's default.
    /// </summary>
    /// <exception cref="ArgumentException">The agent is not available, or does not offer the model.</exception>
    private static AgentChoice Chosen(string agent, string? model, IReadOnlyList<AgentEntry> listed)
    {
        var entry = Available(agent, listed);

        if (model is null)
        {
            return new AgentChoice(entry.Name, Named(entry.DefaultModel));
        }

        return Offered(entry, model) is { } offered
            ? new AgentChoice(entry.Name, offered)
            : throw new ArgumentException(
                $"Agent '{entry.Name}' does not offer the model '{model}'. Its models: {ModelsOf(entry)}.");
    }

    /// <summary>
    /// The agent's own spelling of a model it offers, or null when it offers none such. Matched
    /// without case so "Opus" finds "opus".
    /// </summary>
    private static string? Offered(AgentEntry entry, string model) =>
        entry.Models.FirstOrDefault(name => string.Equals(name, model, StringComparison.OrdinalIgnoreCase));

    /// <summary>The agent's entry in the listing, when it can be run on this machine.</summary>
    /// <exception cref="ArgumentException">It cannot, said with the listing's own reason.</exception>
    private static AgentEntry Available(string agent, IReadOnlyList<AgentEntry> listed)
    {
        var entry = listed.FirstOrDefault(
            candidate => string.Equals(candidate.Name, agent, StringComparison.OrdinalIgnoreCase));

        return entry switch
        {
            { Available: true } => entry,
            { } unavailable => throw new ArgumentException(
                $"Agent '{unavailable.Name}' is not available. {unavailable.UnavailableReason}"),
            null => throw new ArgumentException(
                $"Agent '{agent}' is not available. This tool could not ask it for its models."),
        };
    }

    /// <summary>
    /// The reviewer when none was named: the other agent, so the review is independent of the
    /// writing, or the same agent when no other is available (ADR-008 §6). The same agent is still
    /// a fresh session, because every step is one.
    /// </summary>
    private static string OtherThan(string agent, IReadOnlyList<AgentEntry> listed) =>
        listed.FirstOrDefault(entry =>
            entry.Available && !string.Equals(entry.Name, agent, StringComparison.OrdinalIgnoreCase))?.Name
        ?? agent;

    private static string ModelsOf(AgentEntry entry) =>
        entry.Models.Count <= ModelsNamed
            ? string.Join(", ", entry.Models)
            : $"{string.Join(", ", entry.Models.Take(ModelsNamed))} and {entry.Models.Count - ModelsNamed} more";

    /// <summary>
    /// A workflow step with the choice made at start written onto it: the reviewer on a Review, the
    /// agent on every other agent step. The choice lives on the steps (ADR-006), so the run's table
    /// needs nothing new.
    /// </summary>
    /// <remarks>
    /// The step's own name wins. A model belongs to its agent, so a step that names its own agent
    /// keeps its own model too, unchecked, and a null one there means that agent's configured
    /// default rather than a model chosen for a different agent. A step that names only a model
    /// keeps that model and takes the chosen agent, which must offer it; it is stored as that agent
    /// spells it, as a model chosen at start is, because an agent may not take "OpenCode/Big-Pickle"
    /// for "opencode/big-pickle".
    /// </remarks>
    /// <param name="reviewer">The reviewer the person named, or null when it was picked for them.</param>
    /// <exception cref="ArgumentException">
    /// The step names only a model, and the agent it takes does not offer it.
    /// </exception>
    private static WorkflowStep Stamped(
        WorkflowStep step,
        AgentChoice writing,
        AgentChoice reviewing,
        string? reviewer,
        IReadOnlyList<AgentEntry> listed)
    {
        if (ChoiceFor(step, writing, reviewing) is not { } choice)
        {
            return step;
        }

        if (Named(step.Model) is not { } model)
        {
            return step with { Agent = choice.Agent, Model = choice.Model };
        }

        var entry = Available(choice.Agent, listed);

        if (Offered(entry, model) is { } offered)
        {
            return step with { Agent = choice.Agent, Model = offered };
        }

        var review = step.Kind == RunStepKind.Review;

        throw new ArgumentException(
            $"Step '{step.Name}' names the model '{model}' but no agent, so it would run under "
            + (review ? $"the reviewer, '{entry.Name}'" : $"'{entry.Name}'")
            + $", which does not offer that model. Its models: {ModelsOf(entry)}."
            + (review && reviewer is null ? PickedBecause(writing, reviewing, listed) : ""));
    }

    /// <summary>
    /// Why a reviewer nobody named is the one it is, said after a refusal that names it, because
    /// the person never chose that agent and may not know where it came from.
    /// </summary>
    private static string PickedBecause(
        AgentChoice writing, AgentChoice reviewing, IReadOnlyList<AgentEntry> listed)
    {
        if (!string.Equals(reviewing.Agent, writing.Agent, StringComparison.OrdinalIgnoreCase))
        {
            return " No reviewer was chosen, so the review goes to the agent that is not writing the change.";
        }

        // The reviewer fell back to the writer, so the agent that would have reviewed is named with
        // its own reason, in the sentence a refusal of that agent would use.
        var missing = listed
            .Where(entry => !entry.Available
                && !string.Equals(entry.Name, writing.Agent, StringComparison.OrdinalIgnoreCase))
            .Select(entry => $" Agent '{entry.Name}' is not available."
                + (Named(entry.UnavailableReason) is { } reason ? $" {reason}" : ""));

        return " No reviewer was chosen and no other agent is available, so the writing agent reviews too."
            + string.Concat(missing);
    }

    /// <summary>
    /// The choice made at start that a step takes: the reviewer's on a Review, the writer's on every
    /// other agent step. Null for a step that is not an agent's or names its own agent.
    /// </summary>
    private static AgentChoice? ChoiceFor(WorkflowStep step, AgentChoice writing, AgentChoice reviewing)
    {
        if (step.Performer != RunPerformer.Agent || Named(step.Agent) is not null)
        {
            return null;
        }

        return step.Kind == RunStepKind.Review ? reviewing : writing;
    }

    /// <summary>
    /// Why a list of steps cannot be run at all, or null when it can.
    /// </summary>
    /// <remarks>
    /// Checked once, at start, before a run exists. Prepare must come first because every other
    /// step works inside the copy it makes, and land last because it is what publishes the work.
    /// An approve step is performed by a person and is not refused: the run stops there and waits
    /// until an answer arrives. The first review or approve step must not come right after prepare
    /// either, because the draft pull request opens once the step before it has been pushed (#144)
    /// and prepare pushes nothing. The list's stages must never move backwards and must end in Delivery,
    /// so the board only ever shows a run moving left to right — since a default stage is never
    /// earlier than the step before it, only an explicitly given stage can trip either of those.
    /// Anything else about a list is the business of whoever edits it.
    /// </remarks>
    private static string? Unrunnable(IReadOnlyList<WorkflowStep> list)
    {
        if (list.Count == 0)
        {
            return "This list of steps is empty. A run needs at least a prepare step first and a land step last.";
        }

        if (list[0].Kind != RunStepKind.Prepare)
        {
            return "A run's first step must be a prepare step, because every other step works inside the copy it makes.";
        }

        if (list[^1].Kind != RunStepKind.Land)
        {
            return "A run's last step must be a land step, because nothing else publishes the work.";
        }

        if (BoundaryIn(list.Select(step => step.Kind)) == 1)
        {
            return "This list's first review or approve step comes right after prepare, and nothing "
                + "has been pushed for a draft pull request to point at. A step that writes a "
                + "commit must come before it.";
        }

        var stages = Workflow.DefaultStages(list.Select(step => (step.Kind, step.Stage)));

        for (var position = 1; position < stages.Count; position++)
        {
            if (stages[position] < stages[position - 1])
            {
                return "This list's steps move backwards on the board: a step's stage must never "
                    + "come before the stage of the step before it, so a run only ever moves forward.";
            }
        }

        if (stages[^1] != RunStage.Delivery)
        {
            return "A run's last step must sit in the Delivery stage, because that is where the board shows a finished run.";
        }

        return null;
    }

    /// <summary>
    /// Where a run's first review or approve step sits, or null when its list has neither.
    /// </summary>
    /// <remarks>
    /// The point the run's pull request opens as a draft before (#144): the step before this one
    /// has been pushed, so there is a branch for the draft to point at, and a person pausing at a
    /// gate has the run's account in front of them. Taken from the run's own list, which is the
    /// snapshot it started with (ADR-004), and never judged per step.
    /// </remarks>
    private static int? BoundaryIn(IEnumerable<RunStepKind> kinds)
    {
        var position = 0;

        foreach (var kind in kinds)
        {
            if (kind is RunStepKind.Review or RunStepKind.Approve)
            {
                return position;
            }

            position++;
        }

        return null;
    }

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
                    directory, commit, StepFiles.PathOf(run, position, step), cancellationToken);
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

    public async Task<DiscardResult?> DiscardAsync(string id)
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
            return await DiscardHeldAsync(id, undoPublished: true);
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
    private async Task<DiscardResult?> DiscardHeldAsync(string id, bool undoPublished)
    {
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        if (!run.State.IsEnded())
        {
            return DiscardRefused("This run has not ended, so cancel it first, then discard it.");
        }

        if (IsStopping(id))
        {
            return DiscardRefused("This run is still stopping, so try again in a moment.");
        }

        if (undoPublished)
        {
            await UndoPublishedAsync(run);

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
    /// Closes an ended run's open pull request, deletes its branch, and puts its card back where it
    /// started — unless the pull request was merged, which leaves all of it alone.
    /// </summary>
    /// <remarks>
    /// Each failure is logged and the rest carries on: a run that cannot be cleared from the board
    /// is worse than a branch left behind.
    /// </remarks>
    private async Task UndoPublishedAsync(Run run)
    {
        if (run.PullRequestNumber is { } number)
        {
            PullRequestState state;

            try
            {
                state = await pullRequests.StateAsync(run.Repository, number, _stopping.Token);
            }
            catch (Exception ex)
            {
                // Unread, a merged pull request cannot be told from an open one.
                logger.LogWarning(ex, "Could not read the state of pull request #{Number} for run {RunId}", number, run.Id);

                return;
            }

            if (state is PullRequestState.Merged)
            {
                logger.LogInformation(
                    "Run {RunId}'s pull request #{Number} was merged, so nothing it published is touched.",
                    run.Id, number);

                return;
            }

            if (state is PullRequestState.Open)
            {
                try
                {
                    await pullRequests.CloseAsync(run.Repository, number, _stopping.Token);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not close pull request #{Number} for run {RunId}", number, run.Id);
                }
            }
        }

        if (run.Branch is { Length: > 0 } branch)
        {
            try
            {
                await branches.DeleteAsync(run.Repository, branch, _stopping.Token);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not delete branch {Branch} for run {RunId}", branch, run.Id);
            }
        }

        if (run is { ItemId: { Length: > 0 } itemId, StartedFromStatus: { Length: > 0 } status })
        {
            // Another run of the card is under way, and the card is where that one put it. Only one
            // under way counts: an ended one may never move the card, and two ended runs discarded
            // at once both move it to the same inherited column.
            if (runs.All().Any(other => other.Id != run.Id && other.ItemId == itemId && !other.State.IsEnded()))
            {
                logger.LogInformation(
                    "Run {RunId}'s card is left where it is: another run of it is under way.", run.Id);

                return;
            }

            try
            {
                if (!await board.MoveAsync(itemId, status, _stopping.Token))
                {
                    logger.LogWarning("Could not move the card for run {RunId} back to {Status}: the board has no such column", run.Id, status);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not move the card for run {RunId} back to {Status}", run.Id, status);
            }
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
            var deciding = IsPause(step);

            // A pause is answered by its choice, which its move names (ADR-009 §5). Words alone
            // there would be recorded as a plain answer and resolve nothing, leaving the loop
            // neither carried on nor ended.
            if (deciding && answer is null)
            {
                return Refused("This run is paused: choose continue, accept or stop.");
            }

            // Stop is a cancel, not an answer: the run is ended rather than carried on, and there is
            // nothing to seal. The person's words, if any, belong to an answer they did not give.
            // This request already holds the run's one writer slot, which the cancel needs.
            if (deciding && answer == DecideAnswer.Stop)
            {
                var cancelled = await CancelHeldAsync(id);

                return cancelled switch
                {
                    null => null,
                    { Succeeded: true } => new AnswerResult { Succeeded = true, Detail = "The run was cancelled at the pause." },
                    _ => Refused(cancelled.Detail),
                };
            }

            var attempt = AttemptFor(id);

            PersonStepResult result;

            try
            {
                result = await personSteps.AnswerAsync(run, position, words, attempt.Token);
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

            // The caller names the event: at a pause the answer itself, so the choice outlives the
            // process (ADR-009 §5). Stop was a cancel, and never reaches here.
            var answered = deciding && answer == DecideAnswer.Continue ? StepEvent.Continue
                : deciding && answer == DecideAnswer.Accept ? StepEvent.Accept
                : StepEvent.Answer;

            if (Moving(
                    id,
                    position,
                    answered,
                    result.Detail,
                    otherChanges: current => current.Recording(position, result.Commit, sessionId: null)) is null)
            {
                return runs.Find(id) is null
                    ? null
                    : Refused("The answer was sealed, but the run had moved on and could not record it.");
            }

            // The answer is a step that wrote a commit, so the draft's account is one step stale
            // the moment it lands: rebuilt before the run carries on. Both happen after this
            // request returns — the rebuild asks GitHub, and what comes next is an agent's work —
            // so a person who sent an answer is not left holding a browser connection open.
            Launch(
                id,
                attempt,
                async () =>
                {
                    ResolveDecide(id, position, deciding ? answer : null);

                    await KeepPullRequestCurrentAsync(id, position);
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
            // refused, nothing else would offer it its slot again until a run ends.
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
            var detail = await CloseDraftAsync(
                run, started ? RunEdits.CancelledByAPerson : RunEdits.CancelledBeforeItStarted);

            if (Moving(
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

    public async Task<ResumeResult?> ResumeAsync(string id)
    {
        // The same one-writer slot an answer and a cancel take, so a resume never races one of
        // them, or another resume, in the same working copy.
        if (!_writing.TryAdd(id, 0))
        {
            return runs.Find(id) is null
                ? null
                : ResumeRefused("This run is already being answered, cancelled or resumed.");
        }

        try
        {
            // Read only with the slot held, so a request that read the run before taking it cannot
            // resume from a snapshot another answer, cancel or resume has since moved past.
            if (runs.Find(id) is not { } run)
            {
                return null;
            }

            // A run that is working, waiting at a person's step, or stopped between two steps has
            // not ended; a finished run has nothing to go back to.
            if (!run.State.IsEnded())
            {
                return ResumeRefused("This run has not ended, so there is nothing to resume.");
            }

            if (run.State is RunState.Finished)
            {
                return ResumeRefused("This run has finished, so there is nothing to resume.");
            }

            // The ended step is the run's one step that failed, was interrupted or was cancelled.
            if (run.CurrentPosition is not { } position)
            {
                return ResumeRefused("This run has no step to resume.");
            }

            var step = run.Steps[position];

            // Prepare has no working copy to go back to, and neither has a run that never made one.
            if (step.Kind == RunStepKind.Prepare || run.Directory is not { Length: > 0 } directory)
            {
                return ResumeRefused("This run has no working copy to resume from, so run the card again.");
            }

            if (!Directory.Exists(directory))
            {
                return ResumeRefused("This run's working copy is gone, so run the card again.");
            }

            if ((_workspaces.TryGetValue(id, out var held) ? held : RebuildWorkspace(run)) is null)
            {
                return ResumeRefused("This run's working copy cannot be rebuilt, so run the card again.");
            }

            // A tool's or an agent's step that started but recorded no starting point cannot be
            // taken back to the point it began at (#190). A step that ended before it began changed
            // nothing, and a person's step never started.
            var wentBack = step.Performer != RunPerformer.Person && step.StartedAt is not null;

            if (wentBack && step.StartCommit is not { Length: > 0 })
            {
                return ResumeRefused("This step started but recorded no starting point, so it cannot be resumed.");
            }

            // The last pass in this process may still be unwinding, and its failure report could
            // reach the board after this resume reports Started.
            if (_attempts.TryGetValue(id, out var resting) && !resting.Work.IsCompleted)
            {
                return ResumeRefused("This run's last attempt is still coming to rest, so it cannot be resumed yet.");
            }

            var name = Name(step);
            var attempt = step.Attempt;
            string? head;

            try
            {
                // What the ended attempt left is committed, never discarded.
                if (await commits.AnythingChangedAsync(directory, _stopping.Token))
                {
                    await CommitLeftBehindAsync(run, position, step, directory, attempt);
                }

                if (wentBack)
                {
                    await GoBackAsync(run, position, step, directory, name, attempt);
                }

                head = step.Performer == RunPerformer.Person
                    ? null
                    : await commits.HeadAsync(directory, _stopping.Token);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Run {RunId} could not record its resume", id);

                return ResumeRefused(
                    "What the run left could not be committed, so it was not resumed. Its commits "
                    + "so far are kept, and it can be resumed again.");
            }

            // The attempt goes up and the step's fields are cleared; a person's step goes back to Waiting.
            if (Moving(id, position, StepEvent.Resume, startCommit: head) is not { } moved)
            {
                return ResumeRefused(
                    "The run could not be moved back to the step, so it was not resumed. What it "
                    + "left is committed, and it can be resumed again.");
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
                    // reason to stop a resume that has already made its move.
                    logger.LogWarning(ex, "Run {RunId} could not reopen its pull request #{Number}", id, number);
                }
            }
            else
            {
                // A fresh run stands with only the steps before the ended one behind it, so the
                // draft is offered at the last step before the boundary, not the ended step itself:
                // otherwise resuming a step before the boundary would open a draft too early.
                await KeepPullRequestCurrentAsync(id, position - 1);
            }

            await reporter.ReportAsync(moved, RunMoment.Started, _stopping.Token);

            if (step.Performer == RunPerformer.Person)
            {
                logger.LogInformation("Run {RunId} was resumed and waits again at {Step}.", id, step.Name);

                // No pass of this run will end to say so, and the resume may have ended a hold.
                StartWaitingRuns();

                return new ResumeResult
                {
                    Succeeded = true,
                    Detail = $"The run was resumed at {name}; it waits for an answer.",
                };
            }

            var next = _attempts[id] = new Attempt(_stopping.Token);

            Launch(id, next, () => ContinueAsync(id, position, next));

            // Resuming the run that held the queue ends the hold, and the resumed run itself may
            // take the last slot or go over the limit: a resume never queues.
            StartWaitingRuns();

            logger.LogInformation(
                "Run {RunId} was resumed at {Step} as attempt {Attempt}.", id, step.Name, attempt + 1);

            return new ResumeResult
            {
                Succeeded = true,
                Detail = $"The run was resumed at {name} as attempt {attempt + 1}.",
            };
        }
        finally
        {
            _writing.TryRemove(id, out _);
        }
    }

    /// <summary>
    /// Restores the starting point's files and marks the go-back with a commit whose tree equals it.
    /// Nothing is reset and nothing is force-pushed.
    /// </summary>
    private async Task GoBackAsync(Run run, int position, RunStep step, string directory, string name, int attempt)
    {
        var tip = await commits.HeadAsync(directory, _stopping.Token);

        await commits.RestoreAsync(directory, step.StartCommit!, _stopping.Token);

        try
        {
            await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = $"Resume {name} {AgentStepRunner.Card(run)} — attempt {attempt + 1}",
                    StageEverything = true,
                    Trailers = ResumeTrailers(run, position, name, step.StartCommit!, attempt + 1),
                },
                _stopping.Token);
        }
        catch
        {
            // Put the files back as the ended attempt left them, or the next resume would commit
            // this restore as that attempt's leftovers.
            await commits.RestoreAsync(directory, tip, CancellationToken.None);

            throw;
        }

        if (run.Branch is { Length: > 0 } branch)
        {
            // A push that fails is logged inside PushAsync and does not stop the resume.
            await commits.PushAsync(directory, branch, _stopping.Token);
        }
    }

    /// <summary>
    /// Commits what the ended attempt left in the working copy, marked with the step's own ending:
    /// the outcome word for its state, and this attempt's number and cause.
    /// </summary>
    private async Task CommitLeftBehindAsync(
        Run run,
        int position,
        RunStep step,
        string directory,
        int attempt)
    {
        var outcome = step.State switch
        {
            RunStepState.Failed => StepOutcome.Failed,
            RunStepState.Interrupted => StepOutcome.Interrupted,
            _ => StepOutcome.Cancelled,
        };

        var name = Name(step);

        // A Resolve killed mid-merge leaves the merge open. Closing it first keeps this commit from
        // concluding the merge, which would fold the base branch into the branch as its ancestor.
        await baseMerge.CloseAnyAsync(directory, _stopping.Token);

        var stepBase = await commits.HeadAsync(directory, _stopping.Token);

        await commits.WriteAsync(
            new StepCommitRequest
            {
                Directory = directory,
                Subject = $"Left behind by {name} {AgentStepRunner.Card(run)} — attempt {attempt}",
                StageEverything = true,
                Trailers = StepTrailers.For(
                    run,
                    name,
                    position,
                    stepBase,
                    outcome,
                    attempt: attempt,
                    cause: StepTrailers.CauseOf(attempt)),
            },
            _stopping.Token);

        if (run.Branch is { Length: > 0 } branch)
        {
            await commits.PushAsync(directory, branch, _stopping.Token);
        }
    }

    /// <summary>
    /// The trailers on the commit that marks a resume. Written directly rather than through
    /// <see cref="StepTrailers.For"/> because it is not the end of a step and has no outcome.
    /// </summary>
    private static IReadOnlyList<KeyValuePair<string, string>> ResumeTrailers(
        Run run,
        int position,
        string step,
        string stepBase,
        int attempt)
    {
        var trailers = new List<KeyValuePair<string, string>>
        {
            new("Run-Id", run.Id),
            new("Step", step),
            new("Step-Position", position.ToString(CultureInfo.InvariantCulture)),
            new("Step-Base", stepBase),
        };

        if (run.CardNumber is { } number)
        {
            trailers.Add(new KeyValuePair<string, string>("Card", $"{run.Repository}#{number}"));
        }

        if (run.ItemId is { Length: > 0 } itemId)
        {
            trailers.Add(new KeyValuePair<string, string>("Board-Item", itemId));
        }

        trailers.Add(new KeyValuePair<string, string>("Attempt", attempt.ToString(CultureInfo.InvariantCulture)));
        trailers.Add(new KeyValuePair<string, string>("Cause", "person"));

        return trailers;
    }

    /// <summary>The one sentence a run that cannot be resumed is told, for the caller to hand on.</summary>
    private static ResumeResult ResumeRefused(string detail) => new() { Succeeded = false, Detail = detail };

    /// <summary>
    /// A fresh Check to insert after a step, copying the Check's agent and model (ADR-006) and
    /// marking it as the round of the check loop it belongs to.
    /// </summary>
    private static RunStep CheckOnly(RunStep check, int round) => new()
    {
        Name = check.Name,
        Kind = RunStepKind.Check,
        Performer = check.Performer,
        Agent = check.Agent,
        Model = check.Model,
        Origin = RunStepOrigin.CheckLoop,
        Round = round,
    };

    /// <summary>Whether a step is a pause a loop inserted, recognised by its origin and not its name.</summary>
    private static bool IsPause(RunStep step) =>
        step.Kind == RunStepKind.Approve
        && step.Origin != RunStepOrigin.Workflow;

    /// <summary>
    /// What answering a pause does to the loop, after the answer has been sealed. Continue starts
    /// the next round — a Fix and a Review, or a Fix and a Check — and the bound counts from the
    /// pause, so the person gets a full new bound; Accept ends the loop, leaving the review's Must
    /// fix findings open, or a failing Check not passed, for the pull request.
    /// </summary>
    private void ResolveDecide(string runId, int position, DecideAnswer? answer)
    {
        if (answer is null)
        {
            // An ordinary approve step, not a pause: nothing to resolve.
            return;
        }

        if (runs.Find(runId) is not { } run)
        {
            return;
        }

        if (run.Steps[position].Origin == RunStepOrigin.CheckLoop)
        {
            ResolveCheckPause(runId, position, run, answer.Value);

            return;
        }

        if (run.Steps[position].Origin == RunStepOrigin.LandLoop)
        {
            ResolveLandPause(runId, position, run, answer.Value);

            return;
        }

        if (answer == DecideAnswer.Accept)
        {
            // Accept ends the loop. When the pause came from a Fix, the Review that was already
            // queued to re-read it sits directly after the Decide and has nothing left to judge, so
            // the queued loop steps are dropped and the run moves on to Check with the open findings
            // noted on the pull request.
            runs.Update(runId, current => current
                .RemovingLoopStepsAfter(position)
                .WithStep(position, step => step with { AcceptedOpenFindings = true }));

            logger.LogInformation("Run {RunId} accepted its review as it is, with open findings.", runId);

            return;
        }

        var pause = run.Steps[position];
        var next = (pause.Round ?? 0) + 1;

        // Continue. The step directly after the pause is a Review of the same loop when the pause came
        // from a Fix — the Review that was already queued to re-read it. The person's answer goes to a
        // fresh Fix of the next round, and that Review then judges the Fix's work, so a Fix is inserted
        // before it and the waiting Review is marked with the same round. Anything else means the pause
        // came from a Review, and the loop carries on with a Fix and then a fresh Review of the next
        // round; the bound counts from the pause, not from here.
        if (position + 1 < run.Steps.Count
            && run.Steps[position + 1] is { Kind: RunStepKind.Review } waiting
            && waiting.Origin == pause.Origin)
        {
            runs.Update(runId, current => current
                .InsertingAfter(position, RunStage.Review,
                    [FixAfter(current, position) with { Origin = RunStepOrigin.ReviewLoop, Round = next }])
                .WithStep(position + 2, step => step with { Round = next }));

            logger.LogInformation(
                "Run {RunId} carries on from the pause with a Fix before the review that was waiting.", runId);

            return;
        }

        var review = run.Steps.Take(position).LastOrDefault(step => step.Kind == RunStepKind.Review);

        if (review is null)
        {
            logger.LogWarning("Run {RunId} carried on from a pause with no review before it to answer.", runId);

            return;
        }

        runs.Update(runId, current => current.InsertingAfter(
            position, RunStage.Review, ReviewRound(current, position, review, next)));

        logger.LogInformation("Run {RunId} carries on from the pause with a Fix and a Review.", runId);
    }

    /// <summary>
    /// What answering a check pause does, after the answer has been sealed: Continue inserts a Fix
    /// and a Check of the next round after the pause — or, when the Check said BLOCKED, the Check
    /// alone, in the pause's round (#173) — and Accept drops the loop's waiting steps and marks the
    /// Decide accepted, so the run moves on to Land without a passing check (#195).
    /// </summary>
    /// <remarks>
    /// The Check it answers is the step directly before the pause. If that is not a Check the pause
    /// is malformed, which is logged and left alone rather than thrown: nothing a step's answer
    /// reaches should crash the run.
    /// </remarks>
    private void ResolveCheckPause(string runId, int position, Run run, DecideAnswer answer)
    {
        if (position - 1 < 0 || run.Steps[position - 1].Kind != RunStepKind.Check)
        {
            logger.LogWarning("Run {RunId} carried on from a check pause with no check before it to answer.", runId);

            return;
        }

        var pause = run.Steps[position];
        var check = run.Steps[position - 1];

        if (answer == DecideAnswer.Accept)
        {
            runs.Update(runId, current => current
                .RemovingLoopStepsAfter(position)
                .WithStep(position, step => step with { AcceptedOpenFindings = true }));

            logger.LogInformation("Run {RunId} accepted its check as it is, without a passing check.", runId);

            return;
        }

        // A blocked Check runs no Fix, because the agent cannot fix the machine. Continue runs the
        // Check again alone, keeping the pause's round: the bound counts from the pause (#173).
        if (check.CheckVerdict == CheckVerdict.Blocked)
        {
            runs.Update(runId, current => current.InsertingAfter(
                position, check.Stage, [CheckOnly(check, pause.Round ?? 0)]));

            logger.LogInformation("Run {RunId} checks again after a blocked check, with no fix.", runId);

            return;
        }

        var round = (pause.Round ?? 0) + 1;

        runs.Update(runId, current => current.InsertingAfter(
            position, check.Stage, CheckRound(current, position, check, round)));

        logger.LogInformation("Run {RunId} carries on from the check pause with a Fix and a Check.", runId);
    }

    /// <summary>
    /// What answering a Land-loop pause does, after the answer has been sealed: Continue inserts
    /// one Resolve of the next round after the pause, and Accept marks the Decide accepted and
    /// inserts nothing, so the run lands without trying the base merge again (ADR-008 §3, #167).
    /// </summary>
    /// <remarks>
    /// Stop never reaches here: it is a cancel, met before any pause is resolved. Accept lands the
    /// branch as it is, and the conflict is resolved on GitHub, which the pull request says.
    /// </remarks>
    private void ResolveLandPause(string runId, int position, Run run, DecideAnswer answer)
    {
        if (answer == DecideAnswer.Accept)
        {
            runs.Update(runId, current => current
                .WithStep(position, step => step with { AcceptedOpenFindings = true }));

            logger.LogInformation("Run {RunId} accepted landing without the base merged in.", runId);

            return;
        }

        var pause = run.Steps[position];
        var round = (pause.Round ?? 0) + 1;

        // The person's words reach the new Resolve as the nearest gate's answer, the way any step
        // after a pause gets them. Continue grants a fresh bound, so the count starts here.
        runs.Update(runId, current => current.InsertingAfter(
            position, RunStage.Delivery,
            [FixAfter(current, position) with
            {
                Name = "Resolve",
                Origin = RunStepOrigin.LandLoop,
                Round = round,
            }]));

        logger.LogInformation("Run {RunId} resolves its conflict again from the pause.", runId);
    }

    /// <summary>The step a run is sitting at when a person owes it an answer, or null.</summary>
    /// <remarks>
    /// The first step that has not succeeded, and only when a person performs it, it is still
    /// waiting, and the run has actually reached it. Every step starts waiting, so the moment it
    /// began waiting is what tells a gate the run has arrived at from one it has not walked to yet
    /// — without it, answering one gate would open the next one early. A run that failed after its
    /// gate is not waiting, and answering it then would be answering something already answered —
    /// resuming a failed run is a different card.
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

    public async Task<MergeResult?> MergeAsync(string id)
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
            return await MergeHeldAsync(id);
        }
        finally
        {
            _writing.TryRemove(id, out _);
        }
    }

    /// <summary>The merge itself, with the run's one-writer slot already held by the caller.</summary>
    private async Task<MergeResult?> MergeHeldAsync(string id)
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
    /// Ends every run a restart left mid-step, as interrupted.
    /// </summary>
    /// <remarks>
    /// Only a step performed by the tool or the agent is ended this way — a step a person
    /// performs is left waiting, because nothing was lost when the tool stopped. A run stopped
    /// between two steps has no running step and is left as it is (<c>STEP_MOVES_SPEC.md</c> §4,
    /// C4). The project board is never told: moving a card backwards because a machine was
    /// switched off is worse than leaving it where its owner put it. Every stored run's
    /// transcript is closed regardless, or a tab that opens a finished run's transcript after a
    /// restart waits forever for an end that will now never arrive.
    /// <para>
    /// A queued run is left alone, and its transcript is not closed: a closed stream drops every
    /// later event, so the run's transcript would stay empty once it starts. It still waits after
    /// the restart, and starts here if there is room and nothing holds the queue (#200).
    /// </para>
    /// </remarks>
    public Task EndInterruptedRunsAsync(CancellationToken cancellationToken = default)
    {
        foreach (var run in runs.All())
        {
            if (IsQueued(run))
            {
                continue;
            }

            var interrupted = run.Steps.ToList().FindIndex(step =>
                step.State == RunStepState.Running
                && step.Performer is RunPerformer.Tool or RunPerformer.Agent);

            if (interrupted >= 0)
            {
                Moving(run.Id, interrupted, StepEvent.Interrupt, "The tool was stopped before this step finished.");
            }

            events.Close(run.Id);
        }

        StartWaitingRuns();

        return Task.CompletedTask;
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
            // the run lands. A resumed Land, or one the person accepted, lands without a trial.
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

            // A step already Running at the position the walk begins from was started by a resume:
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
                // would record it with no starting point, and nothing could resume it from one.
                if (_stopping.IsCancellationRequested)
                {
                    logger.LogInformation(
                        "Run {RunId} stopped with the tool before {Step} began.", runId, run.Steps[position].Name);

                    await InterruptBeforeAsync(runId, position);

                    return;
                }

                // Null when the run was discarded mid-run, and there is nothing left to report into,
                // or when the move was refused, which is logged.
                if (Moving(runId, position, StepEvent.Start, startCommit: startCommit) is not { } started)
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

            AgentStepResult result;

            try
            {
                result = await steps.RunAsync(current, position, brief, attempt.Token, _stopping.Token);
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                await StopAsync(
                    runId, position, "The application stopped before the step finished.", @event: StepEvent.Interrupt);

                return;
            }
            catch (Exception) when (PersonCancelled(attempt.Token))
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Run {RunId} failed during {Step}", runId, step.Name);

                await StopAsync(runId, position, $"The {Name(step)} step could not be run: {ex.Message}");

                return;
            }

            // A Check that said FAIL is the one failed step the tool tries again (ADR-008 §3): it
            // goes round with a Fix and another Check, or, once its loop has no rounds left, moves
            // past to a Decide pause (#195). A Check that said BLOCKED moves past to that same
            // pause at once, with no Fix (#173). Either way it is recorded as RequestFix: not
            // succeeded, because it found a broken change or a machine block, and not failed,
            // because a step marked failed anywhere in the list ends the whole run and stops
            // landing.
            var checkAgain = CheckLoop.GoesRound(current, position, result.CheckVerdict);
            var checkPauses = CheckLoop.Pauses(current, position, result.CheckVerdict);

            if (!result.Succeeded && !checkAgain && !checkPauses)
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
                        : StepEvent.Fail);

                return;
            }

            if (Moving(
                    runId,
                    position,
                    checkAgain || checkPauses ? StepEvent.RequestFix : StepEvent.Finish,
                    checkPauses
                        ? $"{result.Detail} A person decides how to go on."
                        : checkAgain
                            ? $"{result.Detail} A fix and another {Name(step)} follow."
                            : result.Detail,
                    otherChanges: run => run.Recording(
                        position, result.Commit, result.SessionId, result.RanWith, result.CheckVerdict)) is null)
            {
                return;
            }

            // Before the loop decides anything, so a review that ends the run has its findings in
            // the pull request's description already.
            await KeepPullRequestCurrentAsync(runId, position);

            if (checkPauses)
            {
                // After the draft is updated, so an open draft already shows the failing Check
                // before the run stops on it (#195).
                PauseAt(
                    runId,
                    position,
                    result.CheckVerdict == CheckVerdict.Blocked
                        ? "The check was blocked by something outside the change, so no fix was tried."
                        : $"{RoundsOf(CheckLoop.MaxFixes)} of fixes did not make the check pass.",
                    RunStepOrigin.CheckLoop);

                return;
            }

            if (checkAgain)
            {
                CheckAgain(runId, position);
            }
            else if (step.Stage == RunStage.Review && result.Flag is { } flag)
            {
                // A pause raised by the reviewer or the fixer in its own words: the Decide step shows
                // the category and the question, and the loop stops rather than going round.
                PauseAt(runId, position, $"{flag.Category}: {flag.Question}", RunStepOrigin.ReviewLoop);

                return;
            }
            else if (step.Kind == RunStepKind.Review && step.Stage == RunStage.Review && result.HadNoProgress)
            {
                PauseAt(
                    runId,
                    position,
                    "The review repeated an earlier finding, so another round will not change it.",
                    RunStepOrigin.ReviewLoop);

                return;
            }
            else if (result.Verdict == ReviewVerdict.Revise
                && !GoRoundAgain(runId, position))
            {
                return;
            }

            if (runs.Find(runId) is not { } walked)
            {
                return;
            }

            run = walked;

            // A Resolve that succeeded is checked before Land is reached again: an ordinary Check,
            // so its loop takes a FAIL or a BLOCKED the same way every other Check is taken.
            if (IsResolve(step) && result.Succeeded)
            {
                runs.Update(runId, current => current.InsertingAfter(
                    position, RunStage.Delivery, [ResolveCheck(current, position, step)]));

                run = runs.Find(runId) ?? run;
            }

            position++;
        }
    }

    /// <summary>
    /// The trial merge before Land: lands when the branch is clean, inserts a Resolve when it
    /// conflicts and rounds are left, and pauses when they are used up (ADR-008 §3, #167).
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

        // A resumed Land runs as it stands, and a Land the person accepted runs without a trial.
        if (run.Steps[land].State == RunStepState.Running || LandLoop.LastPauseAccepted(run))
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
            // The same shape as a failed push: nothing was published, and a resume tries again.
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
            // run resumable, exactly as the stop just before Land does when there is no trial.
            logger.LogInformation("Run {RunId} stopped with the tool while it checked its branch.", runId);

            await InterruptBeforeAsync(runId, land);

            return false;
        }
        catch (Exception) when (PersonCancelled(attempt.Token))
        {
            return false;
        }

        if (conflicted.Count == 0)
        {
            await LandAsync(runId, attempt);

            return false;
        }

        var resolves = LandLoop.ResolvesSinceLastPause(run);

        if (resolves < LandLoop.MaxResolves)
        {
            var round = NextResolveRound(run);

            runs.Update(runId, current => current.InsertingAfter(
                land - 1, RunStage.Delivery,
                [FixAfter(current, land) with
                {
                    Name = "Resolve",
                    Origin = RunStepOrigin.LandLoop,
                    Round = round,
                }]));

            logger.LogInformation(
                "Run {RunId} resolves its conflict with {Base} before landing.", runId, run.BaseBranch);

            return true;
        }

        // The bound is spent: a conflict is the person's to judge. The pause sits directly before
        // Land, and carries the round the loop really reached rather than the step before it,
        // which may be a Check the loop inserted.
        PauseAt(
            runId,
            land - 1,
            $"The branch still conflicts with {run.BaseBranch} after "
                + $"{RoundsOf(LandLoop.MaxResolves, sentenceCase: false)} "
                + $"of resolving it: {FilesNamed(conflicted)}.",
            RunStepOrigin.LandLoop,
            LastResolveRound(run));

        return false;
    }

    /// <summary>The round the next Resolve takes: one past the last one, or 1 when none has run.</summary>
    private static int NextResolveRound(Run run) => LastResolveRound(run) + 1;

    /// <summary>The highest round among the run's Resolve steps, or 0 when none has run.</summary>
    private static int LastResolveRound(Run run) =>
        run.Steps
            .Where(step => IsResolve(step))
            .Select(step => step.Round ?? 0)
            .DefaultIfEmpty(0)
            .Max();

    /// <summary>A Check to insert after a Resolve, copying the nearest earlier Check's agent and model.</summary>
    private static RunStep ResolveCheck(Run run, int after, RunStep resolve)
    {
        var check = run.Steps.Take(after).LastOrDefault(step => step.Kind == RunStepKind.Check);

        return new RunStep
        {
            Name = check?.Name ?? "Check",
            Kind = RunStepKind.Check,
            Performer = RunPerformer.Agent,
            Agent = check?.Agent,
            Model = check?.Model,
            Origin = RunStepOrigin.LandLoop,
            Round = resolve.RoundIn(RunStepOrigin.LandLoop),
        };
    }

    /// <summary>Whether a step is a Resolve: an Edit the Land loop inserted.</summary>
    private static bool IsResolve(RunStep step) =>
        step.Kind == RunStepKind.Edit && step.Origin == RunStepOrigin.LandLoop;

    /// <summary>A list of file names, at most five, then how many were left unnamed.</summary>
    private static string FilesNamed(IReadOnlyList<string> files)
    {
        var named = string.Join(", ", files.Take(5));

        return files.Count > 5 ? $"{named}, and {files.Count - 5} more" : named;
    }

    /// <summary>
    /// The review loop, after a review that asked for changes: a Fix and another Review inserted
    /// directly after it, or a Decide pause once the loop's bound is used up.
    /// </summary>
    /// <remarks>
    /// ADR-008 §3. The bound is read off the rounds: the review's own round says how many passes have
    /// happened, its <see cref="Run.RoundsSinceLastPause"/> how many since the last Decide pause, so a
    /// person who kept answering Continue gets a fresh bound each time and a run resumed partway round
    /// counts exactly as one that never stopped. A Review without a bound starts no loop, and neither
    /// does one outside the Review stage: a loop in PlanReview is not decided yet. Each inserted step
    /// copies its agent and model from the step of its kind before it (ADR-006), so whoever was chosen
    /// to fix and to review keeps doing so every round.
    /// <para>
    /// Reaching the bound pauses the loop at a Decide step rather than failing the run (#165, and
    /// #171's review): the draft stays open, and the run has not ended, so nothing after the Review
    /// is drawn as skipped.
    /// </para>
    /// </remarks>
    /// <returns>Whether the run carries on.</returns>
    private bool GoRoundAgain(string runId, int position)
    {
        if (runs.Find(runId) is not { } run)
        {
            return false;
        }

        var review = run.Steps[position];

        if (review is not { MaxFixes: { } bound, Stage: RunStage.Review })
        {
            return true;
        }

        if (run.RoundsSinceLastPause(position, RunStepOrigin.ReviewLoop) >= bound)
        {
            logger.LogInformation(
                "Run {RunId} reached its bound of {Bound} fixes with the review still asking for changes; it pauses.",
                runId, bound);

            PauseAt(
                runId,
                position,
                $"{RoundsOf(bound)} of review did not reach a clean review.",
                RunStepOrigin.ReviewLoop);

            return false;
        }

        var round = review.RoundIn(RunStepOrigin.ReviewLoop) + 1;

        runs.Update(runId, current => current.InsertingAfter(
            position, RunStage.Review, ReviewRound(current, position, review, round)));

        logger.LogInformation("Run {RunId} goes round the review loop again after {Step}.", runId, review.Name);

        return true;
    }

    /// <summary>
    /// A Fix and a fresh Review to insert after a step, each copying its agent and model from the
    /// step of its kind before it (ADR-006), and both marked as the round of the review loop they
    /// belong to. The Review keeps the bound of the review it restates.
    /// </summary>
    private static RunStep[] ReviewRound(Run run, int after, RunStep review, int round) =>
    [
        FixAfter(run, after) with { Origin = RunStepOrigin.ReviewLoop, Round = round },
        new()
        {
            Name = review.Name,
            Kind = RunStepKind.Review,
            Performer = review.Performer,
            Agent = review.Agent,
            Model = review.Model,
            MaxFixes = review.MaxFixes,
            Origin = RunStepOrigin.ReviewLoop,
            Round = round,
        },
    ];

    /// <summary>
    /// Inserts the pause — an approve-kind step a loop names Decide, performed by a person —
    /// directly after a step, in that step's stage, and leaves the run waiting at it. The pause
    /// carries the loop's origin and the round it paused in. The run then waits exactly as it does
    /// at any approve step (#145): no report, the transcript still live, and only an answer moves it.
    /// </summary>
    private void PauseAt(string runId, int position, string reason, RunStepOrigin loop, int? round = null)
    {
        runs.Update(runId, current => current
            .InsertingAfter(position, current.Steps[position].Stage,
            [
                new RunStep
                {
                    Name = DecideName,
                    Kind = RunStepKind.Approve,
                    Performer = RunPerformer.Person,
                    Detail = reason,
                    Origin = loop,
                    Round = round ?? current.Steps[position].RoundIn(loop),
                },
            ])
            .Waiting(position + 1));

        logger.LogInformation("Run {RunId} pauses at a Decide step after {Position}.", runId, position);
    }

    /// <summary>
    /// The Check loop, after a Check that said FAIL and still has rounds left: a Fix and another
    /// Check inserted directly after it, in its stage.
    /// </summary>
    /// <remarks>
    /// ADR-008 §3. The caller has already counted the rounds against <see cref="CheckLoop.MaxFixes"/>;
    /// once they are used up the Check pauses instead, and never fails the run (#195). The inserted
    /// Check copies its agent and model from the Check that failed, and both it and the Fix carry the
    /// check loop's origin and the next round.
    /// </remarks>
    private void CheckAgain(string runId, int position)
    {
        if (runs.Find(runId) is not { } run)
        {
            return;
        }

        var check = run.Steps[position];
        var round = check.RoundIn(RunStepOrigin.CheckLoop) + 1;

        runs.Update(runId, current => current.InsertingAfter(position, check.Stage, CheckRound(current, position, check, round)));

        logger.LogInformation("Run {RunId} fixes what {Step} found and checks again.", runId, check.Name);
    }

    /// <summary>
    /// A Fix and a fresh Check to insert after a step, copying the Check's agent and model
    /// (ADR-006) and marking both as the round of the check loop they belong to.
    /// </summary>
    private static RunStep[] CheckRound(Run run, int after, RunStep check, int round) =>
    [
        FixAfter(run, after) with { Origin = RunStepOrigin.CheckLoop, Round = round },
        CheckOnly(check, round),
    ];

    /// <summary>
    /// A Fix for a loop to insert after a position, copying its agent and model from the nearest
    /// Edit before it (ADR-006).
    /// </summary>
    private static RunStep FixAfter(Run run, int position)
    {
        var edit = run.Steps.Take(position).LastOrDefault(step => step.Kind == RunStepKind.Edit);

        // An ordinary Edit named Fix: there is no Fix kind, and none is needed.
        return new()
        {
            Name = "Fix",
            Kind = RunStepKind.Edit,
            Performer = Workflow.PerformerOf(RunStepKind.Edit),
            Agent = edit?.Agent,
            Model = edit?.Model,
        };
    }

    /// <summary>A number of review rounds as a sentence begins it, as "Five rounds".</summary>
    private static string RoundsOf(int count, bool sentenceCase = true)
    {
        string[] words = ["No", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten"];

        var number = count >= 0 && count < words.Length ? words[count] : count.ToString(CultureInfo.InvariantCulture);

        if (!sentenceCase)
        {
            number = char.ToLowerInvariant(number[0]) + number[1..];
        }

        return count == 1 ? $"{number} round" : $"{number} rounds";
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

        // A Land step already Running was started by a resume: its starting point is recorded and
        // it was already moved, so landing runs as it stands rather than being started again.
        var resumed = walked.Steps[land].State == RunStepState.Running;

        // Read before the lock, since nothing may be awaited inside one.
        var startCommit = resumed ? null : await StartingPointAsync(walked, attempt);

        // The tool stopping cut the read short, and landing is left to begin after the restart.
        if (!resumed && _stopping.IsCancellationRequested)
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

            if (resumed)
            {
                finished = walked;
            }
            else if (Moving(runId, land, StepEvent.Start, startCommit: startCommit) is { } started)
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

            await StopAsync(runId, land, result.Detail);

            return;
        }

        var landCommit = await LandedAtAsync(finished);

        var landed = Moving(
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
        if (landed is not null && result.PullRequestNumber is not null)
        {
            await reporter.ReportAsync(landed, RunMoment.PullRequestOpened, attempt.Token);
        }

        logger.LogInformation("Run {RunId} finished. {Detail}", runId, result.Detail);

        // The run is over. A tab still watching its transcript needs to be told so, rather than
        // sit open waiting for a live tail that will now never arrive.
        events.Close(runId);
    }

    /// <summary>
    /// Keeps the run's draft pull request in step with the run, after a step that wrote a commit:
    /// opens the draft once the step before the boundary has been pushed, and rebuilds its
    /// description while it is open.
    /// </summary>
    /// <remarks>
    /// A run with no review or approve step has no draft and never gets one — its pull request
    /// opens at landing, exactly as it did before #144. Nothing here can fail the run: a GitHub
    /// that refused is tried again after the next step, and landing opens the pull request itself
    /// if the draft never made it.
    /// </remarks>
    private async Task KeepPullRequestCurrentAsync(string runId, int position)
    {
        if (runs.Find(runId) is not { } run)
        {
            return;
        }

        if (run.PullRequestNumber is { } number)
        {
            await RefreshDescriptionAsync(run, number);

            return;
        }

        if (BoundaryIn(run.Steps.Select(step => step.Kind)) is not { } boundary
            || position + 1 < boundary)
        {
            return;
        }

        await OpenDraftAsync(run);
    }

    /// <summary>
    /// Opens the run's pull request as a draft, pointing at the branch the step before the
    /// boundary just pushed.
    /// </summary>
    /// <remarks>
    /// Stored on the run the moment it exists, so the board shows it while the run is under way.
    /// A draft that could not be opened is logged rather than failed: the run's own step
    /// succeeded, and the next step tries again.
    /// </remarks>
    private async Task OpenDraftAsync(Run run)
    {
        if (run is not
            {
                Directory: { Length: > 0 } directory,
                Branch: { Length: > 0 } branch,
                BaseBranch: { Length: > 0 } baseBranch,
                BaseCommit: { Length: > 0 } baseCommit,
            })
        {
            return;
        }

        try
        {
            var size = await commits.MeasureAsync(directory, baseCommit, "HEAD", _stopping.Token);
            var body = await pullRequestWords.BodyAsync(run, size, _stopping.Token);

            var opened = await pullRequests.OpenAsync(
                new NewPullRequest
                {
                    Repository = run.Repository,
                    Head = branch,
                    Base = baseBranch,
                    Title = PullRequestWords.Title(run),
                    Body = body,
                    Draft = true,
                },
                _stopping.Token);

            runs.Update(run.Id, current => current with
            {
                PullRequestNumber = opened.Number,
                PullRequestUrl = opened.Url,
            });

            logger.LogInformation("Run {RunId} opened draft pull request #{Number}", run.Id, opened.Number);
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // The tool is stopping. Nothing is owed to GitHub from here.
        }
        catch (Exception ex)
        {
            // Broad on purpose: this runs between two of the run's own steps, and a run must never
            // stall because the draft could not be opened. The step that just finished is already
            // recorded, and the next step tries again.
            logger.LogWarning(ex, "Run {RunId} could not open its draft pull request", run.Id);
        }
    }

    /// <summary>
    /// Rebuilds the description of the run's draft pull request, out of the run's facts and its
    /// files as they stand.
    /// </summary>
    /// <remarks>
    /// The description is the account of the run so far, so it is rebuilt after every step that
    /// wrote a commit rather than only at the end (#144): at an approval pause the person reads
    /// the plan and the reviews as they stand. A read or a write that failed is logged and the
    /// step's own work is untouched — the next step rebuilds it again.
    /// </remarks>
    private async Task RefreshDescriptionAsync(Run run, int number)
    {
        if (run is not { Directory: { Length: > 0 } directory, BaseCommit: { Length: > 0 } baseCommit })
        {
            return;
        }

        try
        {
            var size = await commits.MeasureAsync(directory, baseCommit, "HEAD", _stopping.Token);
            var body = await pullRequestWords.BodyAsync(run, size, _stopping.Token);

            await pullRequests.UpdateBodyAsync(run.Repository, number, body, _stopping.Token);
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // The tool is stopping. Nothing is owed to GitHub from here.
        }
        catch (Exception ex)
        {
            // Broad for the same reason opening the draft is: a step that succeeded is never
            // undone by a description that could not be rebuilt, and the next step rebuilds it.
            logger.LogWarning(ex, "Run {RunId} could not rebuild its pull request description", run.Id);
        }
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
            return Moving(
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
    /// when the tool stopping ended it, or by <see cref="StepEvent.RunOutOfAllowance"/> when the
    /// account's allowance ran out. The steps after it stay waiting.
    /// </summary>
    /// <remarks>
    /// Only <see cref="StepEvent.Fail"/> closes the draft and tells the project board. The board is
    /// told only if somebody asked for that — moving a card backwards because a machine had a bad
    /// minute, or because an allowance ran out, is worse than leaving it where its owner put it, so
    /// that moment is unmapped by default. It is never told while the tool is stopping: a machine
    /// switching off is not the run failing, as <see cref="EndInterruptedRunsAsync"/> also holds.
    /// </remarks>
    private async Task StopAsync(
        string runId,
        int position,
        string detail,
        string? commit = null,
        string? sessionId = null,
        StepRanWith? ranWith = null,
        StepEvent @event = StepEvent.Fail)
    {
        try
        {
            detail = await CloseDraftIfAnyAsync(runId, position, detail, @event);

            var stopped = Moving(
                runId,
                position,
                @event,
                detail,
                otherChanges: run => run.Recording(position, commit, sessionId, ranWith));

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
                await RefreshDescriptionAsync(stopped, number);
            }

            // An allowance ending is not the card failing: the work is left where it is and the
            // board is not told, so a person can resume it once the window resets (#197).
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
    /// Closes the draft a run opened, when a <see cref="StepEvent.Fail"/> ends it before landing;
    /// any other ending leaves the draft open and says so in the step's own sentence.
    /// </summary>
    /// <remarks>
    /// A run that failed would otherwise leave a pull request nobody will finish asking to be
    /// reviewed (#144). An ending at landing is the one exception: the draft is where the run's work
    /// is visible from, and landing's own sentence already says what is and is not published, so it is
    /// left for the person to look at. An interrupt or an allowance ending leaves the draft open for a
    /// resume to pick up where it was (#197).
    /// </remarks>
    /// <returns>The detail to record, with a sentence about the draft when there was one.</returns>
    private async Task<string> CloseDraftIfAnyAsync(string runId, int position, string detail, StepEvent @event)
    {
        if (runs.Find(runId) is not { } run || position >= run.Steps.Count - 1)
        {
            return detail;
        }

        if (@event != StepEvent.Fail)
        {
            return run.PullRequestNumber is not null
                ? $"{detail} Its draft pull request was left open."
                : detail;
        }

        return await CloseDraftAsync(run, detail);
    }

    /// <summary>
    /// Closes the run's draft pull request, when it has one, and says so after the sentence given.
    /// </summary>
    /// <remarks>
    /// Shared by a failure and a cancel: neither opens a pull request, and a draft left open would
    /// be one nobody will finish asking to be reviewed.
    /// </remarks>
    private async Task<string> CloseDraftAsync(Run run, string detail)
    {
        if (run.PullRequestNumber is not { } number)
        {
            return detail;
        }

        // The tool is stopping, so a close attempted here could only be cancelled on the way to
        // GitHub and recorded as a close that failed. Saying the draft was left open is the truth
        // — and it is what a restart says too: EndInterruptedRunsAsync leaves drafts where they are.
        if (_stopping.IsCancellationRequested)
        {
            return $"{detail} Its draft pull request was left open.";
        }

        try
        {
            await pullRequests.CloseAsync(run.Repository, number, _stopping.Token);
        }
        catch (Exception ex)
        {
            // Broad on purpose: this runs on the way to recording a failure or a cancel, and either
            // must be recorded whatever the draft does. A close that did not happen is said in words.
            logger.LogWarning(ex, "Run {RunId} could not close its draft pull request #{Number}", run.Id, number);

            return $"{detail} Its draft pull request could not be closed.";
        }

        return $"{detail} The draft pull request was closed.";
    }

    /// <summary>
    /// Moves a step through the store, and says so when the move is refused rather than throwing.
    /// </summary>
    /// <remarks>
    /// A refused move on a run that has already ended lost a race to a cancel, a failure or an
    /// interrupt, and is logged quietly. Any other refusal is a bug somewhere: it is logged as an
    /// error, and the run's transcript is closed. A run discarded while it worked is no error at all.
    /// </remarks>
    /// <returns>The run as stored after the move, or null when it was refused or the run is gone.</returns>
    private Run? Moving(
        string runId,
        int position,
        StepEvent @event,
        string? detail = null,
        string? startCommit = null,
        Func<Run, Run>? otherChanges = null)
    {
        switch (runs.Move(runId, position, @event, detail, startCommit, otherChanges))
        {
            case MoveResult.Moved moved:
                return moved.Run;

            case MoveResult.Refused refused when refused.Run.State.IsEnded():
                logger.LogInformation(
                    "Run {RunId} had already ended, so step {Position} was not moved by {Event}: {Detail}",
                    runId, position, @event, refused.Detail);

                return null;

            case MoveResult.Refused refused:
                logger.LogError(
                    "Run {RunId} could not move step {Position} by {Event}, because it is {State}: {Detail}",
                    runId, position, @event, refused.State, refused.Detail);

                // Nothing in this process will move the run again, so a watching tab is told so
                // rather than left waiting for an end that never arrives.
                events.Close(runId);

                return null;

            case MoveResult.NoSuchRun:
                return null;

            default:
                throw new UnreachableException();
        }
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

    private static string Name(RunStep step) => step.Name.ToLowerInvariant();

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
