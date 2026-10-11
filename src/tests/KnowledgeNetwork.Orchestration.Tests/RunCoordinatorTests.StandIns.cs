using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

public sealed partial class RunCoordinatorTests
{
    /// <summary>Steps that see the whole run, so one can answer by a step's origin as well as its name.</summary>
    private sealed class ShapedSteps(Func<Run, int, AgentStepResult> answer) : IAgentStepRunner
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
    private sealed class ListSource(IReadOnlyList<WorkflowStep> steps) : IWorkflowSource
    {
        public IReadOnlyList<WorkflowStep> Steps() => steps;
    }

    /// <summary>
    /// Steps that are handed the token, so one can give up on a cancelled token the way a real step
    /// runner does.
    /// </summary>
    private sealed class CancellableSteps(Func<string, CancellationToken, AgentStepResult> answer)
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
    private sealed class WaitingSteps(SqliteRunStore store, string waitAt) : IAgentStepRunner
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
    private sealed class FinishingSteps(string finishAt) : IAgentStepRunner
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
    /// Steps that go fine, except that the first run to reach the named step holds there until the
    /// test releases it, and then reports what the test chose.
    /// </summary>
    /// <remarks>
    /// Only the first run to arrive is held, so a run that starts later passes the same step: a test
    /// can hold one run while another walks past it.
    /// </remarks>
    private sealed class HeldSteps(string holdAt, AgentStepResult? afterRelease = null) : IAgentStepRunner
    {
        private readonly TaskCompletionSource _holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _arrivals;

        /// <summary>Finishes once the first run to reach the held step is holding there.</summary>
        public Task Holding => _holding.Task;

        /// <summary>Whether the held step is still running: neither released nor cancelled.</summary>
        public bool IsHolding { get; private set; }

        /// <summary>Run while a cancel is being recorded, so a test can hold a cancel open.</summary>
        public Func<Task>? WhenRecordingCancel { get; init; }

        /// <summary>The id of the run every step was run for, in order.</summary>
        public ConcurrentQueue<string> RanFor { get; } = new();

        public void Release() => _released.TrySetResult();

        public async Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var step = run.Steps[position].Name;

            RanFor.Enqueue(run.Id);

            if (step != holdAt || Interlocked.Increment(ref _arrivals) != 1)
            {
                return PretendSteps.Fine(step);
            }

            IsHolding = true;
            _holding.TrySetResult();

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
    private sealed class CountingSteps : IAgentStepRunner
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
    private sealed class GatedSteps(string holdAt) : IAgentStepRunner
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _arrivals;

        public void Release() => _released.TrySetResult();

        /// <summary>
        /// Waits until this many runs are holding, then a moment longer, so a run that should not have
        /// started has the time to arrive and be counted.
        /// </summary>
        public async Task Arrived(int count)
        {
            for (var attempt = 0; attempt < 100 && Volatile.Read(ref _arrivals) < count; attempt++)
            {
                await Task.Delay(50);
            }

            await Task.Delay(200);
        }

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
                Interlocked.Increment(ref _arrivals);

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
    private sealed class PausingStore(IRunStore inner, Func<Run, bool> pauseAfter) : IRunStore
    {
        private readonly TaskCompletionSource _paused = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly ManualResetEventSlim _carryOn = new();

        private int _pauses;

        /// <summary>Finishes once a thread is held after the update.</summary>
        public Task Paused => _paused.Task;

        public void Carry() => _carryOn.Set();

        public Run Add(Run run, bool start = true) => inner.Add(run, start);

        public Run? Find(string id) => inner.Find(id);

        public IReadOnlyList<Run> All() => inner.All();

        public IReadOnlyList<string> Directories() => inner.Directories();

        public Run? Update(string id, Func<Run, Run> change)
        {
            var updated = inner.Update(id, change);

            if (updated is not null && pauseAfter(updated) && Interlocked.Increment(ref _pauses) == 1)
            {
                _paused.TrySetResult();
                _carryOn.Wait(TimeSpan.FromSeconds(10));
            }

            return updated;
        }

        public MoveResult Move(
            string id,
            int at,
            StepEvent @event,
            string? detail = null,
            string? startCommit = null,
            Func<Run, Run>? otherChanges = null) =>
            inner.Move(id, at, @event, detail, startCommit, otherChanges);

        public IReadOnlyList<StepMove> Moves(string id) => inner.Moves(id);

        public bool Remove(string id) => inner.Remove(id);
    }

    /// <summary>The store, counting how often each run's moves are read.</summary>
    private sealed class CountingStore(IRunStore inner) : IRunStore
    {
        private readonly ConcurrentDictionary<string, int> _movesRead = new(StringComparer.OrdinalIgnoreCase);

        public int MovesReadFor(string id) => _movesRead.GetValueOrDefault(id);

        public Run Add(Run run, bool start = true) => inner.Add(run, start);

        public Run? Find(string id) => inner.Find(id);

        public IReadOnlyList<Run> All() => inner.All();

        public IReadOnlyList<string> Directories() => inner.Directories();

        public Run? Update(string id, Func<Run, Run> change) => inner.Update(id, change);

        public MoveResult Move(
            string id,
            int at,
            StepEvent @event,
            string? detail = null,
            string? startCommit = null,
            Func<Run, Run>? otherChanges = null) =>
            inner.Move(id, at, @event, detail, startCommit, otherChanges);

        public IReadOnlyList<StepMove> Moves(string id)
        {
            _movesRead.AddOrUpdate(id, 1, (_, count) => count + 1);

            return inner.Moves(id);
        }

        public bool Remove(string id) => inner.Remove(id);
    }

    /// <summary>The store, except that it refuses one move as if the table did.</summary>
    private sealed class RefusingStore(IRunStore inner, int position, StepEvent refused) : IRunStore
    {
        public Run Add(Run run, bool start = true) => inner.Add(run, start);

        public Run? Find(string id) => inner.Find(id);

        public IReadOnlyList<Run> All() => inner.All();

        public IReadOnlyList<string> Directories() => inner.Directories();

        public Run? Update(string id, Func<Run, Run> change) => inner.Update(id, change);

        public MoveResult Move(
            string id,
            int at,
            StepEvent @event,
            string? detail = null,
            string? startCommit = null,
            Func<Run, Run>? otherChanges = null) =>
            at == position && @event == refused && inner.Find(id) is { } run
                ? new MoveResult.Refused(run, run.Steps[at].State, "Refused by the test.")
                : inner.Move(id, at, @event, detail, startCommit, otherChanges);

        public IReadOnlyList<StepMove> Moves(string id) => inner.Moves(id);

        public bool Remove(string id) => inner.Remove(id);
    }

    /// <summary>
    /// The store, except that a move with other changes throws where they are applied, as
    /// <see cref="RunEdits.Applying"/> does on a list that has changed since it was decided.
    /// </summary>
    private sealed class ThrowingChangesStore(IRunStore inner, StepEvent at) : IRunStore
    {
        public Run Add(Run run, bool start = true) => inner.Add(run, start);

        public Run? Find(string id) => inner.Find(id);

        public IReadOnlyList<Run> All() => inner.All();

        public IReadOnlyList<string> Directories() => inner.Directories();

        public Run? Update(string id, Func<Run, Run> change) => inner.Update(id, change);

        public MoveResult Move(
            string id,
            int position,
            StepEvent @event,
            string? detail = null,
            string? startCommit = null,
            Func<Run, Run>? otherChanges = null)
        {
            if (@event == at && otherChanges is not null)
            {
                throw new InvalidOperationException("The loop's change did not fit the list.");
            }

            return inner.Move(id, position, @event, detail, startCommit, otherChanges);
        }

        public IReadOnlyList<StepMove> Moves(string id) => inner.Moves(id);

        public bool Remove(string id) => inner.Remove(id);
    }

    /// <summary>The store, refusing every update that adds or drops steps, as a list changed under it would.</summary>
    private sealed class ListRefusingStore(IRunStore inner) : IRunStore
    {
        public Run Add(Run run, bool start = true) => inner.Add(run, start);

        public Run? Find(string id) => inner.Find(id);

        public IReadOnlyList<Run> All() => inner.All();

        public IReadOnlyList<string> Directories() => inner.Directories();

        public Run? Update(string id, Func<Run, Run> change) => inner.Update(id, current =>
        {
            var next = change(current);

            return next.Steps.Count == current.Steps.Count
                ? next
                : throw new InvalidOperationException("The list changed under this write.");
        });

        public MoveResult Move(
            string id,
            int position,
            StepEvent @event,
            string? detail = null,
            string? startCommit = null,
            Func<Run, Run>? otherChanges = null) =>
            inner.Move(id, position, @event, detail, startCommit, otherChanges);

        public IReadOnlyList<StepMove> Moves(string id) => inner.Moves(id);

        public bool Remove(string id) => inner.Remove(id);
    }

    /// <summary>The store, counting which write added, dropped or replaced a run's steps.</summary>
    private sealed class ListChangeStore(IRunStore inner) : IRunStore
    {
        /// <summary>The events whose move added, dropped or replaced steps, in order.</summary>
        public ConcurrentQueue<StepEvent> MovesThatChangedTheList { get; } = new();

        /// <summary>How many updates added, dropped or replaced steps.</summary>
        public int UpdatesThatChangedTheList { get; private set; }

        public Run Add(Run run, bool start = true) => inner.Add(run, start);

        public Run? Find(string id) => inner.Find(id);

        public IReadOnlyList<Run> All() => inner.All();

        public IReadOnlyList<string> Directories() => inner.Directories();

        public Run? Update(string id, Func<Run, Run> change)
        {
            var before = inner.Find(id);
            var after = inner.Update(id, change);

            if (before is not null && after is not null && !SameList(before, after))
            {
                UpdatesThatChangedTheList++;
            }

            return after;
        }

        public MoveResult Move(
            string id,
            int position,
            StepEvent @event,
            string? detail = null,
            string? startCommit = null,
            Func<Run, Run>? otherChanges = null)
        {
            var before = inner.Find(id);
            var result = inner.Move(id, position, @event, detail, startCommit, otherChanges);

            if (result is MoveResult.Moved moved && before is not null && !SameList(before, moved.Run))
            {
                MovesThatChangedTheList.Enqueue(@event);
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

        public IReadOnlyList<StepMove> Moves(string id) => inner.Moves(id);

        public bool Remove(string id) => inner.Remove(id);
    }

    /// <summary>A working copy whose making stops the tool, and then honours its token.</summary>
    private sealed class StoppingWorkspaces(Action stop) : IWorkspaceProvider
    {
        private readonly PretendWorkspaces _inner = new();

        public Task<Workspace> CreateAsync(WorkspaceRequest request, CancellationToken cancellationToken = default)
        {
            stop();

            cancellationToken.ThrowIfCancellationRequested();

            return _inner.CreateAsync(request, cancellationToken);
        }

        public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, cancellationToken);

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
    private sealed class SweepingWorkspaces(bool fails = false) : IWorkspaceProvider
    {
        private readonly PretendWorkspaces _inner = new();

        private readonly TaskCompletionSource _sweeping = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Sweeping => _sweeping.Task;

        public IReadOnlySet<string>? Owned { get; private set; }

        public void Release() => _released.SetResult();

        public Task<Workspace> CreateAsync(WorkspaceRequest request, CancellationToken cancellationToken = default) =>
            _inner.CreateAsync(request, cancellationToken);

        public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, cancellationToken);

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

    /// <summary>A working copy that is made only once the test releases it.</summary>
    private sealed class HeldWorkspaces : IWorkspaceProvider
    {
        private readonly PretendWorkspaces _inner = new();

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

            await _released.Task;

            return await _inner.CreateAsync(request, cancellationToken);
        }

        public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, cancellationToken);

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
    private sealed class CountingCommits : IStepCommits
    {
        private int _heads;

        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult($"head-{Interlocked.Increment(ref _heads)}");

        public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            Task.FromResult(DiffSize.Nothing);

        public Task<string> DiffAsync(string directory, string from, CancellationToken cancellationToken = default) =>
            Task.FromResult("");

        public Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            Task.FromResult("");

        public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(PretendCommits.Head);

        public Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<bool> PushAsync(string directory, string branch, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }

    /// <summary>
    /// Commit answers that go fine until the given read of where the working copy stands, which
    /// stops the tool and then honours its token, as git does when it is killed.
    /// </summary>
    private sealed class HeadsThatStop(int at, Action stop) : IStepCommits
    {
        private int _heads;

        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _heads) == at)
            {
                stop();
            }

            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(PretendCommits.Head);
        }

        public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            Task.FromResult(DiffSize.Nothing);

        public Task<string> DiffAsync(string directory, string from, CancellationToken cancellationToken = default) =>
            Task.FromResult("");

        public Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            Task.FromResult("");

        public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(PretendCommits.Head);

        public Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<bool> PushAsync(string directory, string branch, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }

    /// <summary>Real or pretend commit answers, failing where the test says, as git does when it refuses.</summary>
    private sealed class FailingCommits(IStepCommits inner) : IStepCommits
    {
        public Func<StepCommitRequest, bool>? FailWrite { get; set; }

        public bool FailHead { get; init; }

        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            FailHead
                ? throw new InvalidOperationException("git could not read HEAD.")
                : inner.HeadAsync(directory, cancellationToken);

        public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
            inner.AnythingChangedAsync(directory, cancellationToken);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            inner.MeasureAsync(directory, from, to, cancellationToken);

        public Task<string> DiffAsync(string directory, string from, CancellationToken cancellationToken = default) =>
            inner.DiffAsync(directory, from, cancellationToken);

        public Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            inner.FileAsync(directory, commit, path, cancellationToken);

        public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default) =>
            FailWrite?.Invoke(request) == true
                ? throw new InvalidOperationException("git could not commit.")
                : inner.WriteAsync(request, cancellationToken);

        public Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default) =>
            inner.RestoreAsync(directory, commit, cancellationToken);

        public Task<bool> PushAsync(string directory, string branch, CancellationToken cancellationToken = default) =>
            inner.PushAsync(directory, branch, cancellationToken);
    }

    /// <summary>Builds the brief after doing what the test asked, which may be to throw.</summary>
    private sealed class ThrowingBriefs(Action before) : ITaskBriefBuilder
    {
        public Task<TaskBrief> BuildAsync(Run run, CancellationToken cancellationToken = default)
        {
            before();

            return Task.FromResult(new TaskBrief { Repository = run.Repository, Title = run.CardTitle });
        }
    }

    /// <summary>Landing that goes wrong the way an unexpected error does.</summary>
    private sealed class ThrowingLanding(string message) : ILandingStep
    {
        public Task<LandingResult> RunAsync(Run run, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException(message);
    }

    /// <summary>Landing that records the run it was handed, so a test can read what reached it.</summary>
    private sealed class RecordingLanding : ILandingStep
    {
        public Run? Handed { get; private set; }

        public Task<LandingResult> RunAsync(Run run, CancellationToken cancellationToken = default)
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
    private sealed class RefusingWorkspaces(string sentence) : IWorkspaceProvider
    {
        private readonly PretendWorkspaces _inner = new();

        public Task<Workspace> CreateAsync(WorkspaceRequest request, CancellationToken cancellationToken = default) =>
            throw new WorkspaceException(sentence);

        public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
            _inner.ReleaseAsync(workspace, cancellationToken);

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
    private sealed class StoppingLanding(Action stop) : ILandingStep
    {
        public Task<LandingResult> RunAsync(Run run, CancellationToken cancellationToken = default)
        {
            stop();

            throw new OperationCanceledException();
        }
    }

    /// <summary>A base merge that stops the tool when its trial is asked for.</summary>
    private sealed class StoppingBaseMerge(Action stop) : IBaseMerge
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
    private sealed class HeldBaseMerge : IBaseMerge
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
    private sealed class SilentSteps(IRunEventHub events, string silent = "Plan") : IAgentStepRunner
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

    /// <summary>The person's step, answering with what a real one would, so sequencing is the subject.</summary>
    private sealed class PretendPersonSteps : IPersonStepRunner
    {
        public const string Commit = "fedcba9876543210";

        public const string Detail = "The person answered; the run carries on.";

        public ConcurrentQueue<(int Position, string Words)> Answered { get; } = new();

        public Task<PersonStepResult> AnswerAsync(
            Run run,
            int position,
            string words,
            CancellationToken cancellationToken = default)
        {
            Answered.Enqueue((position, words));

            return Task.FromResult(new PersonStepResult
            {
                Succeeded = true,
                Detail = Detail,
                Commit = Commit,
            });
        }
    }

    /// <summary>A person's step runner that seals the answer after doing what the test asked.</summary>
    private sealed class StoppingPersonSteps(Action stop) : IPersonStepRunner
    {
        public Task<PersonStepResult> AnswerAsync(
            Run run,
            int position,
            string words,
            CancellationToken cancellationToken = default)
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
    private sealed class HoldingPersonSteps(TaskCompletionSource started, Task release) : IPersonStepRunner
    {
        public async Task<PersonStepResult> AnswerAsync(
            Run run,
            int position,
            string words,
            CancellationToken cancellationToken = default)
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
    private sealed class ExplodingPersonSteps : IPersonStepRunner
    {
        public Task<PersonStepResult> AnswerAsync(
            Run run,
            int position,
            string words,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The person's step runner failed.");
    }

    /// <summary>
    /// Answers a file read with the words the test scripted, and remembers every commit and path
    /// it was asked for, so a test can tell which steps were read and which were left alone.
    /// </summary>
    private sealed class WordsCommits(Func<string, string, string> words) : IStepCommits
    {
        public List<(string Commit, string Path)> Asked { get; } = [];

        public Task<string> FileAsync(
            string directory,
            string commit,
            string path,
            CancellationToken cancellationToken = default)
        {
            Asked.Add((commit, path));

            return Task.FromResult(words(commit, path));
        }

        public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult(PretendCommits.Head);

        public Task<bool> AnythingChangedAsync(
            string directory, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<DiffSize> MeasureAsync(
            string directory, string from, string to, CancellationToken cancellationToken = default) =>
            Task.FromResult(DiffSize.Nothing);

        public Task<string> DiffAsync(
            string directory, string from, CancellationToken cancellationToken = default) =>
            Task.FromResult("");

        public Task<string> WriteAsync(
            StepCommitRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(PretendCommits.Head);

        public Task RestoreAsync(
            string directory, string commit, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<bool> PushAsync(
            string directory, string branch, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }
}
