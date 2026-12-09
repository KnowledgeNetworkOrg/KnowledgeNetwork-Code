using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Builders;

public abstract partial class RunCoordinatorTestsBase
{
    /// <summary>Steps that see the whole run, so one can answer by a step's origin as well as its name.</summary>
    private protected sealed class ShapedSteps(Func<Run, int, AgentStepResult> answer) : IAgentStepRunner
    {
        public Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default) =>
            Task.FromResult(answer(run, position));

        public Task<string?> RecordCancelAsync(
            Run run,
            int position,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(PretendSteps.CancelCommit);
    }

    /// <summary>A workflow source that answers with a list the test chose.</summary>
    private protected sealed class ListSource(IReadOnlyList<WorkflowStep> steps) : IWorkflowSource
    {
        public IReadOnlyList<WorkflowStep> Steps() => steps;
    }

    /// <summary>
    /// Steps that are handed the token, so one can give up on a cancelled token the way a real step
    /// runner does.
    /// </summary>
    private protected sealed class CancellableSteps(Func<string, CancellationToken, AgentStepResult> answer)
        : IAgentStepRunner
    {
        public Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default) =>
            Task.FromResult(answer(run.Steps[position].Name, cancellationToken));

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    /// <summary>
    /// Steps that go fine except one, which waits until its token is cancelled, then takes a moment
    /// to come to rest — the way an agent whose process tree is being killed does.
    /// </summary>
    /// <remarks>
    /// Remembers what a test needs to see the order a cancel keeps: the token it was handed, what
    /// the stored row said while it was still unwinding, whether it had come to rest by the time it
    /// was asked to record the cancel, and what the stored row said at that moment.
    /// </remarks>
    private protected sealed class WaitingSteps(IRunStore store, string waitAt) : IAgentStepRunner
    {
        /// <summary>The commit a recorded cancel says it wrote.</summary>
        public const string CancelCommit = "cancel1234567890";

        private readonly TaskCompletionSource _waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Finishes once the waiting step is under way and holding its token.</summary>
        public Task Waiting => _waiting.Task;

        public CancellationToken Handed { get; private set; }

        public RunStepState? StoredWhileUnwinding { get; private set; }

        public bool Rested { get; private set; }

        public bool RestedWhenAskedToRecord { get; private set; }

        public RunStepState? StoredWhenAskedToRecord { get; private set; }

        public ConcurrentQueue<int> CancelledAt { get; } = new();

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var step = run.Steps[position].Name;

            if (step != waitAt)
            {
                return PretendSteps.Fine(step);
            }

            Handed = cancellationToken;
            _waiting.TrySetResult();

            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);

                return PretendSteps.Fine(step);
            }
            finally
            {
                await Task.Delay(200, CancellationToken.None);

                StoredWhileUnwinding = store.Find(run.Id)?.Steps[position].State;
                Rested = true;
            }
        }

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default)
        {
            RestedWhenAskedToRecord = Rested;
            StoredWhenAskedToRecord = store.Find(run.Id)?.Steps[position].State;
            CancelledAt.Enqueue(position);

            return Task.FromResult<string?>(CancelCommit);
        }
    }

    /// <summary>Steps that go fine, one of which is still recording when the cancel arrives.</summary>
    private protected sealed class FinishingSteps(string finishAt) : IAgentStepRunner
    {
        private readonly TaskCompletionSource _agentFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task AgentFinished => _agentFinished.Task;

        public bool StoppingCancelled { get; private set; }

        public ConcurrentQueue<int> CancelledAt { get; } = new();

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var step = run.Steps[position].Name;

            if (step != finishAt)
            {
                return PretendSteps.Fine(step);
            }

            _agentFinished.TrySetResult();

            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }

            StoppingCancelled = stoppingToken.IsCancellationRequested;

            return PretendSteps.Fine(step);
        }

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default)
        {
            CancelledAt.Enqueue(position);

            return Task.FromResult<string?>(PretendSteps.CancelCommit);
        }
    }

    /// <summary>
    /// Steps that go fine, except that a run reaching the named step holds there until the test
    /// releases it, and then reports what the test chose.
    /// </summary>
    /// <remarks>
    /// By default only the first run to arrive is held, so a run that starts later passes the same
    /// step: a test can hold one run while another walks past it. With <see cref="EveryArrival"/>,
    /// every run reaching the step holds until the test releases them all.
    /// </remarks>
    private protected sealed class HeldSteps(string holdAt, AgentStepResult? afterRelease = null) : IAgentStepRunner
    {
        private readonly TaskCompletionSource _holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _arrivals;

        /// <summary>Finishes once the first run to reach the held step is holding there.</summary>
        public Task Holding => _holding.Task;

        /// <summary>Whether the held step is still running: neither released nor cancelled.</summary>
        public bool IsHolding { get; private set; }

        /// <summary>Whether every run reaching the step is held, rather than only the first.</summary>
        public bool EveryArrival { get; init; }

        /// <summary>Run while a cancel is being recorded, so a test can hold a cancel open.</summary>
        public Func<Task>? WhenRecordingCancel { get; init; }

        /// <summary>One signal per run, made by whichever comes first: its first step or the wait for it.</summary>
        private readonly ConcurrentDictionary<string, TaskCompletionSource> _ranFor = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The id of the run every step was run for, in order.</summary>
        public ConcurrentQueue<string> RanFor { get; } = new();

        /// <summary>Finishes once a step has been run for this run: its background work really began.</summary>
        public Task RanForRun(string runId) => Signal(runId).Task;

        public void Release() => _released.TrySetResult();

        private TaskCompletionSource Signal(string runId) =>
            _ranFor.GetOrAdd(runId, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var step = run.Steps[position].Name;

            RanFor.Enqueue(run.Id);
            Signal(run.Id).TrySetResult();

            if (step != holdAt)
            {
                return PretendSteps.Fine(step);
            }

            var arrival = Interlocked.Increment(ref _arrivals);

            if (!EveryArrival && arrival != 1)
            {
                return PretendSteps.Fine(step);
            }

            if (arrival == 1)
            {
                _holding.TrySetResult();
            }

            IsHolding = true;

            try
            {
                await _released.Task.WaitAsync(cancellationToken);
            }
            finally
            {
                IsHolding = false;
            }

            return afterRelease ?? PretendSteps.Fine(step);
        }

        public async Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default)
        {
            if (WhenRecordingCancel is { } hold)
            {
                await hold();
            }

            return PretendSteps.CancelCommit;
        }
    }

    /// <summary>
    /// Steps that go fine after a moment, counting how many are under way at once across every run.
    /// </summary>
    private protected sealed class CountingSteps : IAgentStepRunner
    {
        private int _underWay;

        private int _mostAtOnce;

        /// <summary>The most steps that were ever under way at the same time.</summary>
        public int MostAtOnce => Volatile.Read(ref _mostAtOnce);

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var now = Interlocked.Increment(ref _underWay);

            int most;

            while (now > (most = Volatile.Read(ref _mostAtOnce))
                   && Interlocked.CompareExchange(ref _mostAtOnce, now, most) != most)
            {
            }

            try
            {
                // Long enough for runs that wrongly started together to be seen together.
                await Task.Delay(5, cancellationToken);

                return PretendSteps.Fine(run.Steps[position].Name);
            }
            finally
            {
                Interlocked.Decrement(ref _underWay);
            }
        }

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(PretendSteps.CancelCommit);
    }

    /// <summary>
    /// Steps that go fine, except that every run reaching the named step holds there until the test
    /// releases them all.
    /// </summary>
    private protected sealed class GatedSteps(string holdAt) : IAgentStepRunner
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>One signal per arrival, by how many have arrived, made by whichever comes first: the arrival or the wait.</summary>
        private readonly ConcurrentDictionary<int, TaskCompletionSource> _reached = new();

        private int _arrivals;

        public void Release() => _released.TrySetResult();

        /// <summary>Finishes once this many runs are holding at the step.</summary>
        /// <remarks>
        /// Nothing more is waited for. A run is started or queued inside its own start, so once every
        /// start has returned, one that should not have started already reads as working.
        /// </remarks>
        public Task Arrived(int count) => Reached(count).Task;

        private TaskCompletionSource Reached(int count) =>
            _reached.GetOrAdd(count, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var step = run.Steps[position].Name;

            if (step == holdAt)
            {
                Reached(Interlocked.Increment(ref _arrivals)).TrySetResult();

                await _released.Task.WaitAsync(cancellationToken);
            }

            return PretendSteps.Fine(step);
        }

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(PretendSteps.CancelCommit);
    }

    /// <summary>
    /// The store, except that the first update leaving a run as the test describes holds the thread
    /// that made it, after the write, until the test lets it carry on.
    /// </summary>
    /// <remarks>
    /// The write has landed, so everything else sees the run as it now stands while the work that
    /// wrote it is kept from going any further.
    /// </remarks>
    private protected sealed class PausingStore(IRunStore inner, Func<Run, bool> pauseAfter) : DelegatingRunStore(inner)
    {
        private readonly TaskCompletionSource _paused = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly ManualResetEventSlim _carryOn = new();

        private int _pauses;

        private bool _gaveUp;

        /// <summary>Finishes once a thread is held after the update.</summary>
        public Task Paused => _paused.Task;

        public void Carry()
        {
            if (_gaveUp)
            {
                throw new InvalidOperationException(
                    "PausingStore let the held thread go before the test carried it on.");
            }

            _carryOn.Set();
        }

        public override Run? Update(string id, Func<Run, Run> change)
        {
            var updated = Inner.Update(id, change);

            if (updated is not null && pauseAfter(updated) && Interlocked.Increment(ref _pauses) == 1)
            {
                _paused.TrySetResult();

                if (!_carryOn.Wait(TestWaits.StuckAfter))
                {
                    _gaveUp = true;
                }
            }

            return updated;
        }
    }

    /// <summary>The store, counting how often each run's moves are read.</summary>
    private protected sealed class CountingStore(IRunStore inner) : DelegatingRunStore(inner)
    {
        private readonly ConcurrentDictionary<string, int> _movesRead = new(StringComparer.OrdinalIgnoreCase);

        public int MovesReadFor(string id) => _movesRead.GetValueOrDefault(id);

        public override IReadOnlyList<StepMove> Moves(string id)
        {
            _movesRead.AddOrUpdate(id, 1, (_, count) => count + 1);

            return Inner.Moves(id);
        }
    }

    /// <summary>The store, except that it refuses one move as if the table did.</summary>
    private protected sealed class RefusingStore(IRunStore inner, int position, StepEvent refused) : DelegatingRunStore(inner)
    {
        public override MoveResult Move(
            string id,
            int at,
            StepEvent @event,
            string? detail = null,
            string? startCommit = null,
            Func<Run, Run>? otherChanges = null) =>
            at == position && @event == refused && Inner.Find(id) is { } run
                ? new MoveResult.Refused(run, run.Steps[at].State, "Refused by the test.")
                : Inner.Move(id, at, @event, detail, startCommit, otherChanges);

        public override MoveResult MoveAll(
            string id,
            IReadOnlyList<StepMoveWrite> moves,
            Func<Run, Run>? otherChanges = null,
            IReadOnlyList<StepCost>? costs = null) =>
            moves.Any(move => move.Position == position && move.Event == refused) && Inner.Find(id) is { } run
                ? new MoveResult.Refused(run, run.Steps[position].State, "Refused by the test.")
                : Inner.MoveAll(id, moves, otherChanges, costs);
    }

    /// <summary>
    /// The store, except that a move with other changes throws where they are applied, as
    /// <see cref="RunEdits.Applying"/> does on a list that has changed since it was decided. With
    /// <paramref name="times"/> it throws that many times and then writes, so the write that
    /// records the stop after the throw is let through.
    /// </summary>
    private protected sealed class ThrowingChangesStore(IRunStore inner, StepEvent at, int times = int.MaxValue)
        : DelegatingRunStore(inner)
    {
        private int _thrown;

        public override MoveResult Move(
            string id,
            int position,
            StepEvent @event,
            string? detail = null,
            string? startCommit = null,
            Func<Run, Run>? otherChanges = null)
        {
            if (@event == at && otherChanges is not null && Throws())
            {
                throw new InvalidOperationException("The loop's change did not fit the list.");
            }

            return Inner.Move(id, position, @event, detail, startCommit, otherChanges);
        }

        public override MoveResult MoveAll(
            string id,
            IReadOnlyList<StepMoveWrite> moves,
            Func<Run, Run>? otherChanges = null,
            IReadOnlyList<StepCost>? costs = null)
        {
            if (moves.Any(move => move.Event == at) && otherChanges is not null && Throws())
            {
                throw new InvalidOperationException("The loop's change did not fit the list.");
            }

            return Inner.MoveAll(id, moves, otherChanges, costs);
        }

        private bool Throws() => Interlocked.Increment(ref _thrown) <= times;
    }

    private protected sealed class ListRefusingStore(IRunStore inner) : DelegatingRunStore(inner)
    {
        public override Run? Update(string id, Func<Run, Run> change) => Inner.Update(id, current =>
        {
            var next = change(current);

            return next.Steps.Count == current.Steps.Count
                ? next
                : throw new InvalidOperationException("The list changed under this write.");
        });
    }

    /// <summary>The store, counting which write added, dropped or replaced a run's steps.</summary>
    private protected sealed class ListChangeStore(IRunStore inner) : DelegatingRunStore(inner)
    {
        /// <summary>The events whose move added, dropped or replaced steps, in order.</summary>
        public ConcurrentQueue<StepEvent> MovesThatChangedTheList { get; } = new();

        /// <summary>How many updates added, dropped or replaced steps.</summary>
        public int UpdatesThatChangedTheList { get; private set; }

        public override Run? Update(string id, Func<Run, Run> change)
        {
            var before = Inner.Find(id);
            var after = Inner.Update(id, change);

            if (before is not null && after is not null && !SameList(before, after))
            {
                UpdatesThatChangedTheList++;
            }

            return after;
        }

        public override MoveResult Move(
            string id,
            int position,
            StepEvent @event,
            string? detail = null,
            string? startCommit = null,
            Func<Run, Run>? otherChanges = null)
        {
            var before = Inner.Find(id);
            var result = Inner.Move(id, position, @event, detail, startCommit, otherChanges);

            if (result is MoveResult.Moved moved && before is not null && !SameList(before, moved.Run))
            {
                MovesThatChangedTheList.Enqueue(@event);
            }

            return result;
        }

        public override MoveResult MoveAll(
            string id,
            IReadOnlyList<StepMoveWrite> moves,
            Func<Run, Run>? otherChanges = null,
            IReadOnlyList<StepCost>? costs = null)
        {
            var before = Inner.Find(id);
            var result = Inner.MoveAll(id, moves, otherChanges, costs);

            if (result is MoveResult.Moved moved && before is not null && !SameList(before, moved.Run))
            {
                MovesThatChangedTheList.Enqueue(moves[^1].Event);
            }

            return result;
        }

        /// <summary>
        /// Whether two runs hold the same steps in the same order, so a same-size replacement counts
        /// as a change as an insert does.
        /// </summary>
        private static bool SameList(Run before, Run after) =>
            before.Steps.Select(Shape).SequenceEqual(after.Steps.Select(Shape));

        private static (RunStepKind, string, RunStepOrigin, int?, RunPerformer) Shape(RunStep step) =>
            (step.Kind, step.Name, step.Origin, step.Round, step.Performer);
    }

    /// <summary>A working copy whose making stops the tool, and then honours its token.</summary>
    private protected sealed class StoppingWorkspaces(Action stop) : IWorkspaceProvider, IDisposable
    {
        private readonly PretendWorkspaces _inner = new();

        public void Dispose() => _inner.Dispose();

        public Task<Workspace> CreateAsync(WorkspaceRequest request, CancellationToken cancellationToken = default)
        {
            stop();

            cancellationToken.ThrowIfCancellationRequested();

            return _inner.CreateAsync(request, cancellationToken);
        }

        public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, cancellationToken);

        public Task ReleaseAsync(
            Workspace workspace,
            bool deleteBranch,
            CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, deleteBranch, cancellationToken);

        public Task SweepAsync(IReadOnlySet<string> ownedFolders, CancellationToken cancellationToken = default) =>
            _inner.SweepAsync(ownedFolders, cancellationToken);

        public Workspace Rebuild(
            string repository,
            string directory,
            string branch,
            string baseBranch,
            string baseCommit,
            DateTimeOffset createdAt) =>
            _inner.Rebuild(repository, directory, branch, baseBranch, baseCommit, createdAt);
    }

    /// <summary>A sweep the test releases, which records the folders it was told are owned.</summary>
    private protected sealed class SweepingWorkspaces(bool fails = false) : IWorkspaceProvider, IDisposable
    {
        private readonly PretendWorkspaces _inner = new();

        public void Dispose() => _inner.Dispose();

        private readonly TaskCompletionSource _sweeping = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Sweeping => _sweeping.Task;

        public IReadOnlySet<string>? Owned { get; private set; }

        public void Release() => _released.SetResult();

        public Task<Workspace> CreateAsync(WorkspaceRequest request, CancellationToken cancellationToken = default) =>
            _inner.CreateAsync(request, cancellationToken);

        public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, cancellationToken);

        public Task ReleaseAsync(
            Workspace workspace,
            bool deleteBranch,
            CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, deleteBranch, cancellationToken);

        public async Task SweepAsync(IReadOnlySet<string> ownedFolders, CancellationToken cancellationToken = default)
        {
            Owned = ownedFolders;
            _sweeping.TrySetResult();

            await _released.Task;

            if (fails)
            {
                throw new IOException("The sweep failed.");
            }
        }

        public Workspace Rebuild(
            string repository,
            string directory,
            string branch,
            string baseBranch,
            string baseCommit,
            DateTimeOffset createdAt) =>
            _inner.Rebuild(repository, directory, branch, baseBranch, baseCommit, createdAt);
    }

    /// <summary>
    /// A sweep that waits on its token, so a test can move the clock past the sweep's limit and see
    /// the visit go on.
    /// </summary>
    private protected sealed class TokenWaitingSweep : IWorkspaceProvider, IDisposable
    {
        private readonly PretendWorkspaces _inner = new();

        public void Dispose() => _inner.Dispose();

        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        /// <summary>The token the sweep was given, so a test can see when it is cancelled.</summary>
        public CancellationToken Token { get; private set; }

        public Task<Workspace> CreateAsync(WorkspaceRequest request, CancellationToken cancellationToken = default) =>
            _inner.CreateAsync(request, cancellationToken);

        public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, cancellationToken);

        public Task ReleaseAsync(
            Workspace workspace,
            bool deleteBranch,
            CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, deleteBranch, cancellationToken);

        public async Task SweepAsync(IReadOnlySet<string> ownedFolders, CancellationToken cancellationToken = default)
        {
            Token = cancellationToken;
            _started.TrySetResult();

            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        public Workspace Rebuild(
            string repository,
            string directory,
            string branch,
            string baseBranch,
            string baseCommit,
            DateTimeOffset createdAt) =>
            _inner.Rebuild(repository, directory, branch, baseBranch, baseCommit, createdAt);
    }

    /// <summary>A working copy that is made only once the test releases it.</summary>
    private protected sealed class HeldWorkspaces : IWorkspaceProvider, IDisposable
    {
        private readonly PretendWorkspaces _inner = new();

        public void Dispose() => _inner.Dispose();

        private readonly TaskCompletionSource _creating = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Creating => _creating.Task;

        public CancellationToken Handed { get; private set; }

        public List<Workspace> Released => _inner.Released;

        public void Release() => _released.SetResult();

        public async Task<Workspace> CreateAsync(
            WorkspaceRequest request,
            CancellationToken cancellationToken = default)
        {
            Handed = cancellationToken;
            _creating.TrySetResult();

            await _released.Task.WaitAsync(cancellationToken);

            return await _inner.CreateAsync(request, cancellationToken);
        }

        public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, cancellationToken);

        public Task ReleaseAsync(
            Workspace workspace,
            bool deleteBranch,
            CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, deleteBranch, cancellationToken);

        public Task SweepAsync(IReadOnlySet<string> ownedFolders, CancellationToken cancellationToken = default) =>
            _inner.SweepAsync(ownedFolders, cancellationToken);

        public Workspace Rebuild(
            string repository,
            string directory,
            string branch,
            string baseBranch,
            string baseCommit,
            DateTimeOffset createdAt) =>
            _inner.Rebuild(repository, directory, branch, baseBranch, baseCommit, createdAt);
    }

    /// <summary>
    /// Commit answers that go fine, whose working copy moves on each time it is asked where it
    /// stands, so each recorded starting point can be told apart.
    /// </summary>
    private protected sealed class CountingCommits : DelegatingStepCommits
    {
        private int _heads;

        public CountingCommits()
            : base(new PretendCommits())
        {
        }

        public override Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult($"head-{Interlocked.Increment(ref _heads)}");
    }

    /// <summary>
    /// Commit answers that go fine until the given read of where the working copy stands, which
    /// stops the tool and then honours its token, as git does when it is killed. With
    /// <paramref name="holdUntilCancelled"/> that read does not answer until its token is cancelled,
    /// so the test can cancel the run from outside while the read is under way.
    /// </summary>
    private protected sealed class HeadsThatStop(int at, Action stop, bool holdUntilCancelled = false)
        : DelegatingStepCommits(new PretendCommits())
    {
        private int _heads;

        public override Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _heads) == at)
            {
                stop();

                if (holdUntilCancelled)
                {
                    return HeldAsync(cancellationToken);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(PretendCommits.Head);
        }

        private static async Task<string> HeldAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);

            return PretendCommits.Head;
        }
    }

    /// <summary>Real or pretend commit answers, failing where the test says, as git does when it refuses.</summary>
    private protected sealed class FailingCommits(IStepCommits inner) : DelegatingStepCommits(inner)
    {
        public Func<StepCommitRequest, bool>? FailWrite { get; set; }

        public bool FailHead { get; init; }

        public override Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            FailHead
                ? throw new InvalidOperationException("git could not read HEAD.")
                : Inner.HeadAsync(directory, cancellationToken);

        public override Task<string> WriteAsync(
            StepCommitRequest request, CancellationToken cancellationToken = default) =>
            FailWrite?.Invoke(request) == true
                ? throw new GitCommandException("git could not commit.")
                : Inner.WriteAsync(request, cancellationToken);
    }

    /// <summary>Builds the brief after doing what the test asked, which may be to throw.</summary>
    private protected sealed class ThrowingBriefs(Action before) : ITaskBriefBuilder
    {
        public Task<TaskBrief> BuildAsync(Run run, CancellationToken cancellationToken = default)
        {
            before();

            return Task.FromResult(new TaskBrief { Repository = run.Repository, Title = run.CardTitle });
        }
    }

    /// <summary>Landing that goes wrong the way an unexpected error does.</summary>
    private protected sealed class ThrowingLanding(string message) : ILandingStep
    {
        public Task<LandingResult> RunAsync(
            Run run, CancellationToken cancellationToken = default, string? card = null) =>
            throw new InvalidOperationException(message);
    }

    /// <summary>Landing that records the run it was handed, so a test can read what reached it.</summary>
    private protected sealed class RecordingLanding : ILandingStep
    {
        public Run? Handed { get; private set; }

        public Task<LandingResult> RunAsync(
            Run run, CancellationToken cancellationToken = default, string? card = null)
        {
            Handed = run;

            return Task.FromResult(new LandingResult
            {
                Succeeded = true,
                Detail = "Pushed the branch and marked pull request #50 ready.",
                PullRequestNumber = 50,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
            });
        }
    }

    /// <summary>A working copy that cannot be made, refused with a sentence.</summary>
    private protected sealed class RefusingWorkspaces(string sentence) : IWorkspaceProvider, IDisposable
    {
        private readonly PretendWorkspaces _inner = new();

        public void Dispose() => _inner.Dispose();

        public Task<Workspace> CreateAsync(WorkspaceRequest request, CancellationToken cancellationToken = default) =>
            throw new WorkspaceException(sentence);

        public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, cancellationToken);

        public Task ReleaseAsync(
            Workspace workspace,
            bool deleteBranch,
            CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, deleteBranch, cancellationToken);

        public Task SweepAsync(IReadOnlySet<string> ownedFolders, CancellationToken cancellationToken = default) =>
            _inner.SweepAsync(ownedFolders, cancellationToken);

        public Workspace Rebuild(
            string repository,
            string directory,
            string branch,
            string baseBranch,
            string baseCommit,
            DateTimeOffset createdAt) =>
            _inner.Rebuild(repository, directory, branch, baseBranch, baseCommit, createdAt);
    }

    /// <summary>Landing that is under way when the tool stops, and comes back cancelled.</summary>
    private protected sealed class StoppingLanding(Action stop) : ILandingStep
    {
        public Task<LandingResult> RunAsync(
            Run run, CancellationToken cancellationToken = default, string? card = null)
        {
            stop();

            throw new OperationCanceledException();
        }
    }

    /// <summary>A base merge that stops the tool when its trial is asked for.</summary>
    private protected sealed class StoppingBaseMerge(Action stop) : IBaseMerge
    {
        public Task<IReadOnlyList<string>> TrialAsync(Run run, CancellationToken cancellationToken = default)
        {
            stop();

            throw new OperationCanceledException();
        }

        public Task<IReadOnlyList<string>> StartAsync(Run run, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task AbortAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task CloseAnyAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public IReadOnlyList<string> MarkersIn(string directory, IReadOnlyList<string> files) => [];
    }

    /// <summary>A base merge that holds its trial open until the test lets it go.</summary>
    private protected sealed class HeldBaseMerge : IBaseMerge
    {
        private readonly TaskCompletionSource _trying = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Finishes once the trial is under way and holding.</summary>
        public Task Trying => _trying.Task;

        public void Release() => _released.TrySetResult();

        public async Task<IReadOnlyList<string>> TrialAsync(Run run, CancellationToken cancellationToken = default)
        {
            _trying.TrySetResult();

            await _released.Task;

            return [];
        }

        public Task<IReadOnlyList<string>> StartAsync(Run run, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task AbortAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task CloseAnyAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public IReadOnlyList<string> MarkersIn(string directory, IReadOnlyList<string> files) => [];
    }

    /// <summary>
    /// Steps that wait at Plan until their token is cancelled, and can publish an event on the
    /// test's word, so a test can make the agent speak or fall quiet.
    /// </summary>
    private protected sealed class SilentSteps(IRunEventHub events, string silent = "Plan") : IAgentStepRunner
    {
        private readonly TaskCompletionSource _running = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _broken = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Finishes once the silent step is under way and waiting on its token.</summary>
        public Task Running => _running.Task;

        /// <summary>Publishes one event as if the agent had spoken again.</summary>
        public void Speak(string runId, int position) =>
            events.Publish(runId, position, silent, new AgentSaid("still here"));

        /// <summary>Makes the silent step throw, as an agent that could not be run does.</summary>
        public void Break() => _broken.TrySetException(new InvalidOperationException("boom"));

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var step = run.Steps[position].Name;

            if (step != silent)
            {
                return PretendSteps.Fine(step);
            }

            _running.TrySetResult();

            await _broken.Task.WaitAsync(cancellationToken);

            return PretendSteps.Fine(step);
        }

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(PretendSteps.CancelCommit);
    }

    /// <summary>A person's step runner that seals the answer after doing what the test asked.</summary>
    private protected sealed class StoppingPersonSteps(Action stop) : IPersonStepRunner
    {
        public Task<PersonStepResult> AnswerAsync(
            Run run,
            int position,
            string words,
            CancellationToken cancellationToken = default,
            DecideAnswer? answer = null,
            IReadOnlyList<HeldFileAnswer>? heldFiles = null)
        {
            stop();

            return Task.FromResult(new PersonStepResult
            {
                Succeeded = true,
                Detail = PretendPersonSteps.Detail,
                Commit = PretendPersonSteps.Commit,
            });
        }
    }

    /// <summary>
    /// A person's step runner that holds its answer open, so a test can make a discard race the
    /// answer holding the run's one-writer slot.
    /// </summary>
    private protected sealed class HoldingPersonSteps(TaskCompletionSource started, Task release) : IPersonStepRunner
    {
        public async Task<PersonStepResult> AnswerAsync(
            Run run,
            int position,
            string words,
            CancellationToken cancellationToken = default,
            DecideAnswer? answer = null,
            IReadOnlyList<HeldFileAnswer>? heldFiles = null)
        {
            started.TrySetResult();

            await release.WaitAsync(cancellationToken);

            return new PersonStepResult
            {
                Succeeded = true,
                Detail = PretendPersonSteps.Detail,
                Commit = PretendPersonSteps.Commit,
            };
        }
    }

    /// <summary>A person's step runner that fails the way an unexpected error does.</summary>
    private protected sealed class ExplodingPersonSteps : IPersonStepRunner
    {
        public Task<PersonStepResult> AnswerAsync(
            Run run,
            int position,
            string words,
            CancellationToken cancellationToken = default,
            DecideAnswer? answer = null,
            IReadOnlyList<HeldFileAnswer>? heldFiles = null) =>
            throw new InvalidOperationException("The person's step runner failed.");
    }

    /// <summary>
    /// Answers a file read with the words the test scripted, and remembers every commit and path
    /// it was asked for, so a test can tell which steps were read and which were left alone.
    /// </summary>
    private protected sealed class WordsCommits(Func<string, string, string> words) : DelegatingStepCommits(new PretendCommits())
    {
        public List<(string Commit, string Path)> Asked { get; } = [];

        public override Task<string> FileAsync(
            string directory,
            string commit,
            string path,
            CancellationToken cancellationToken = default)
        {
            Asked.Add((commit, path));

            return Task.FromResult(words(commit, path));
        }
    }

    /// <summary>
    /// A fake clock that says each time something starts waiting on it, so a test moves it on only
    /// when the silence watch is there to see the move, rather than on a timer of its own.
    /// </summary>
    private protected sealed class WaitedOnClock : FakeTimeProvider
    {
        private TaskCompletionSource _waited = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Finishes at the first wait on this clock after it was read.</summary>
        public Task NextWait => Volatile.Read(ref _waited).Task;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);

            Interlocked.Exchange(ref _waited, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();

            return timer;
        }
    }

    /// <summary>A judge that records every call a run makes and does nothing else.</summary>
    private protected sealed class RecordingJudge(
        Func<string, JudgeMoment, int, Task>? onRun = null,
        IReadOnlyList<JudgeQuestion>? asked = null,
        JudgeMoment? askAt = null,
        bool askOnce = false,
        int? askWhenFollowed = null,
        Func<string, int, AnswerReading>? reading = null) : IConflictJudge
    {
        private bool _askedOnce;

        public ConcurrentQueue<(string RunId, JudgeMoment Moment, int Followed, RunStepOrigin? Loop, int? Round)> Calls { get; } = new();

        /// <summary>The position of every decision whose answer the run asked to have read.</summary>
        public ConcurrentQueue<int> Readings { get; } = new();

        public Task<AnswerReading> ReadAnswerAsync(
            string runId,
            int decisionPosition,
            CancellationToken cancellationToken = default)
        {
            Readings.Enqueue(decisionPosition);

            return Task.FromResult(reading?.Invoke(runId, decisionPosition) ?? AnswerReading.NotRead);
        }

        public async Task<IReadOnlyList<JudgeQuestion>> RunAsync(
            string runId,
            JudgeMoment moment,
            int followedPosition,
            JudgeRound? round,
            CancellationToken cancellationToken = default)
        {
            Calls.Enqueue((runId, moment, followedPosition, round?.Loop, round?.Round));

            if (onRun is not null)
            {
                await onRun(runId, moment, followedPosition);
            }

            if (asked is null
                || (askAt is not null && moment != askAt)
                || (askWhenFollowed is not null && followedPosition != askWhenFollowed)
                || (askOnce && _askedOnce))
            {
                return [];
            }

            _askedOnce = true;

            return asked;
        }

        public void RemoveLeftoverFolders()
        {
        }
    }

    /// <summary>A guard whose unallowed files the test moves by hand.</summary>
    private protected sealed class UnallowedFiles(IReadOnlyList<string> files) : ILockedFilesGuard
    {
        public List<string> Files { get; } = [.. files];

        /// <summary>Every card text a whole-change check was handed.</summary>
        public List<string> Cards { get; } = [];

        public List<string> Restored { get; } = [];

        public bool Lapsed { get; init; }

        public Task<IReadOnlyList<string>> HeldAsync(
            string directory,
            Run run,
            string card,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IReadOnlyList<string>> HeldByAsync(
            string directory,
            string commit,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<AllowedVersion> AllowedVersionAsync(
            string directory,
            Run run,
            string path,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AllowedVersion(null, Lapsed && Files.Contains(path)));

        public Task<IReadOnlyList<string>> UnallowedAsync(
            string directory,
            Run run,
            string card,
            CancellationToken cancellationToken = default)
        {
            Cards.Add(card);

            return Task.FromResult<IReadOnlyList<string>>(Files);
        }

        public Task RestoreAllowedAsync(
            string directory,
            Run run,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default)
        {
            Restored.AddRange(paths);

            return Task.CompletedTask;
        }

        public Task PutBackAsync(
            string directory,
            string revision,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    /// <summary>A run in a real working copy whose Land started, failed and kept its starting point.</summary>
    private protected static Run FailedLand(ITestRepository repository, string start)
    {
        var run = TempRun(repository) with { BaseCommit = start };

        return run
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(2, "Made the change.")
            .Succeeded(3, "Reviewed the change: PASS.")
            .Succeeded(4, "The checks passed.")
            .Failed(5, "The work could not be published: GitHub refused.")
            .WithStep(5, step => step with { StartedAt = DateTimeOffset.UtcNow, StartCommit = start });
    }

    private protected static async Task<string> RevAsync(TemplateRepository repository, string revision) =>
        (await repository.Git.RunAsync(repository.Path, ["rev-parse", revision])).StandardOutput.Trim();

    /// <summary>A judge that holds the session at one moment open until the test or a stopped token lets it go.</summary>
    /// <remarks>
    /// <paramref name="afterCancel"/> gives what a reading hands back when a stopped token cut it short,
    /// as a session that had already pressed its questions would; none means the token's exception.
    /// </remarks>
    private protected sealed class GatedJudge(
        JudgeMoment gateAt, Func<string, int, AnswerReading>? afterCancel = null) : IConflictJudge
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public bool Cancelled { get; private set; }

        public void Release() => _release.TrySetResult();

        public async Task<AnswerReading> ReadAnswerAsync(
            string runId,
            int decisionPosition,
            CancellationToken cancellationToken = default)
        {
            if (gateAt != JudgeMoment.AfterAnswer)
            {
                return AnswerReading.NotRead;
            }

            _started.TrySetResult();

            try
            {
                await _release.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;

                return afterCancel?.Invoke(runId, decisionPosition)
                    ?? throw new OperationCanceledException(cancellationToken);
            }

            return AnswerReading.NotRead;
        }

        public async Task<IReadOnlyList<JudgeQuestion>> RunAsync(
            string runId,
            JudgeMoment moment,
            int followedPosition,
            JudgeRound? round,
            CancellationToken cancellationToken = default)
        {
            if (moment != gateAt)
            {
                return [];
            }

            _started.TrySetResult();

            try
            {
                await _release.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;

                throw;
            }

            return [];
        }

        public void RemoveLeftoverFolders()
        {
        }
    }

    private protected static IHowARunGoesSource Judging() =>
        HowARunGoesSource(HowARunGoes.ShippedDefault with
        {
            Judge = new RolePick { Agent = "claude", Model = "haiku" },
        });

    /// <summary>A start-values source that answers these values, with no fallback.</summary>
    private protected static IHowARunGoesSource HowARunGoesSource(HowARunGoes? values = null)
    {
        var source = Substitute.For<IHowARunGoesSource>();

        source.FindAsync(
                Arg.Any<string>(),
                Arg.Any<string?>(),
                Arg.Any<int?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(new HowARunGoesFound(
                new FoundProfile(
                    new ProfileUsed { Name = "default", AskedFor = "default" },
                    values ?? HowARunGoes.ShippedDefault,
                    []),
                null,
                null,
                null));

        return source;
    }

    private protected static JudgeQuestion Question(int session = 1, int place = 0) => new()
    {
        Session = session,
        Place = place,
        Question = "Should the run go on?",
        Reason = "rule-gap",
        Seen = "The change ignores the card.",
        Evidence = "card.md:1",
    };

    /// <summary>
    /// The real judge, on the coordinator's own store, so its never-twice check reads the sessions
    /// the run actually wrote. Its agent presses done and nothing else.
    /// </summary>
    private protected static ConflictJudge RealJudge(WatchedRunStore store, TempFolder folder, IStepCommits? commits = null)
    {
        var server = new ButtonServer(NullLogger<ButtonServer>.Instance) { EngineAddress = "http://127.0.0.1:9" };

        return new ConflictJudge(
            store,
            new RunRecordFile(NullLogger<RunRecordFile>.Instance),
            new PretendBriefs(),
            commits ?? new PretendCommits(),
            new PretendLockedFiles(),
            store,
            new TestAgentRegistry(ScriptedAgent.Judging(server, [])),
            new PretendAgentModels(PretendAgentModels.Claude, PretendAgentModels.Opencode),
            server,
            new FixedOptions<JudgeOptions>(new JudgeOptions { TimeLimitMinutes = 15 }),
            DataFolder.Resolve(folder.Path),
            TimeProvider.System,
            NullLogger<ConflictJudge>.Instance);
    }

    /// <summary>A judge that fails every session it is told to, and asks nothing everywhere else.</summary>
    private protected sealed class ThrowingJudge(JudgeMoment? throwAt = null, RunStepOrigin? loop = null) : IConflictJudge
    {
        public int Throws { get; private set; }

        public Task<IReadOnlyList<JudgeQuestion>> RunAsync(
            string runId,
            JudgeMoment moment,
            int followedPosition,
            JudgeRound? round,
            CancellationToken cancellationToken = default)
        {
            if (throwAt is null
                || (moment == throwAt && (loop is null || round?.Loop == loop)))
            {
                Throws++;

                throw new InvalidOperationException("The judge broke.");
            }

            return Task.FromResult<IReadOnlyList<JudgeQuestion>>([]);
        }

        public Task<AnswerReading> ReadAnswerAsync(
            string runId,
            int decisionPosition,
            CancellationToken cancellationToken = default) =>
            throwAt is null || throwAt == JudgeMoment.AfterAnswer
                ? throw new InvalidOperationException("The judge broke.")
                : Task.FromResult(AnswerReading.NotRead);

        public void RemoveLeftoverFolders()
        {
        }
    }

    /// <summary>A step that seals and pushes its commit as the agent runner does, so a held commit reaches the remote.</summary>
    private protected sealed class PushingSteps(PretendCommits commits, Func<string, AgentStepResult> answer) : IAgentStepRunner
    {
        public Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var result = answer(run.Steps[position].Name);

            if (result.Commit is not null && run.Branch is { Length: > 0 } branch)
            {
                commits.PushAsync(run.Directory!, branch);
            }

            return Task.FromResult(result);
        }

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    /// <summary>
    /// Steps that go fine, each Review pressing PASS unless the test changes what it said: the
    /// function is given the Review's role, how many Reviews of that role ran before it (a retried
    /// one counted again) and the fine result.
    /// </summary>
    private protected static PretendSteps ReviewedByTwo(Func<ReviewerRole, int, AgentStepResult, AgentStepResult> review)
    {
        var ran = new Dictionary<ReviewerRole, int>();

        return new PretendSteps((run, position) =>
        {
            var step = run.Steps[position];
            var fine = PretendSteps.Fine(step.Name);

            if (step.Kind != RunStepKind.Review)
            {
                return fine;
            }

            var role = step.ReviewerRole ?? ReviewerRole.Journey;
            var before = ran.GetValueOrDefault(role);

            ran[role] = before + 1;

            return review(role, before, fine with { Verdict = ReviewVerdict.Pass });
        });
    }

    /// <summary>A run in a real working copy, its branch cut from the repository it is given.</summary>
    private protected static Run TempRun(ITestRepository repository) => new()
    {
        Id = "aaaaaaaa",
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = RunBuilder.Usual().Build().Steps,
        Directory = repository.Path,
        Branch = "run/31-the-agent-steps-0badcafe",
        BaseBranch = "main",
        BaseCommit = "basec0mmit",
    };

    private protected static readonly Flag TooBroad = new() { Category = "scope", Question = "Is this too broad?" };

    private protected static readonly Flag Unrecorded = new() { Category = "adr", Question = "May I change the record?" };
}
