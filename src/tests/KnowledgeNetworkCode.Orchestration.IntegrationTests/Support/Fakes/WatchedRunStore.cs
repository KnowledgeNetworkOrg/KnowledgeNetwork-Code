using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>
/// A test's real SQLite store, which tells a waiting test each time anything is written to it and
/// knows the coordinators built over it, so a wait wakes on a write or on the work coming to rest
/// rather than reading the run on a timer (#620).
/// </summary>
/// <remarks>
/// Everything is handed to the SQLite store unchanged: this only listens. A stand-in store a test
/// wraps around it still writes through it, so it hears those writes too.
/// </remarks>
internal sealed class WatchedRunStore(SqliteRunStore inner) : DelegatingRunStore(inner), IStepCosts, IJudgeSessions
{
    /// <summary>The same store as the one handed to the base, for the members a run store does not have.</summary>
    private readonly SqliteRunStore _sqlite = inner;

    private readonly ConcurrentQueue<RunCoordinator> _coordinators = new();

    private readonly ConcurrentQueue<IDisposable> _leftovers = new();

    private readonly ConcurrentQueue<StepCost> _costsWritten = new();

    private TaskCompletionSource _written = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Finishes at the first write, of anything, after it was read.</summary>
    public Task NextWrite => Volatile.Read(ref _written).Task;

    /// <summary>Told by <see cref="RunCoordinatorBuilder"/> of each coordinator it builds over this store.</summary>
    public void BuiltOver(RunCoordinator coordinator) => _coordinators.Enqueue(coordinator);

    /// <summary>
    /// Told by <see cref="RunCoordinatorBuilder"/> of something it made that the coordinator does not
    /// dispose, so the test's store can.
    /// </summary>
    public void DisposeWhenTestEnds(IDisposable leftover) => _leftovers.Enqueue(leftover);

    /// <summary>Disposes what the builder made and no discard released, once the test is done.</summary>
    public void DisposeLeftovers()
    {
        while (_leftovers.TryDequeue(out var leftover))
        {
            leftover.Dispose();
        }
    }

    /// <summary>
    /// The run's background work under way in any coordinator built over this store, finished when
    /// none has any.
    /// </summary>
    public Task WorkUnderWay(string id) =>
        Task.WhenAll(_coordinators.Select(coordinator => coordinator.WorkUnderWay(id)));

    /// <summary>
    /// Every run's background work under way over this store, finished when there is none: then
    /// nothing is left that could change a run but the test itself.
    /// </summary>
    /// <remarks>
    /// Background work starts only in a person's action, which the test awaits, or inside other
    /// background work, which gives a queued run its place before it finishes. Each coordinator
    /// counts all of its runs' work as one, so the moment one run hands its place to the next is
    /// never read as nothing under way.
    /// </remarks>
    public Task AllWorkUnderWay() =>
        Task.WhenAll(_coordinators.Select(coordinator => coordinator.AllWorkUnderWay()));

    public override Run Add(Run run, bool start = true) => Announced(() => base.Add(run, start));

    public override Run? Update(string id, Func<Run, Run> change) => Announced(() => base.Update(id, change));

    public override MoveResult Move(
        string id,
        int at,
        StepEvent @event,
        string? detail = null,
        string? startCommit = null,
        Func<Run, Run>? otherChanges = null) =>
        Announced(() => base.Move(id, at, @event, detail, startCommit, otherChanges));

    public override MoveResult MoveAll(
        string id,
        IReadOnlyList<StepMoveWrite> moves,
        Func<Run, Run>? otherChanges = null,
        IReadOnlyList<StepCost>? costs = null)
    {
        var result = base.MoveAll(id, moves, otherChanges, costs);

        if (result is MoveResult.Moved && costs is not null)
        {
            foreach (var cost in costs)
            {
                _costsWritten.Enqueue(cost);
            }
        }

        return result;
    }

    /// <summary>
    /// The costs that went into the store with a run's multi-step writes, in the order written, so a
    /// test can say which of a pair's costs reached it.
    /// </summary>
    public IReadOnlyList<StepCost> CostsWrittenWithMovesOf(string id) =>
        [.. _costsWritten.Where(cost => string.Equals(cost.RunId, id, StringComparison.OrdinalIgnoreCase))];

    public override bool Remove(string id) => Announced(() => base.Remove(id));

    public void Record(StepCost cost) => Announced(() => { _sqlite.Record(cost); return true; });

    public RunSpend SpentBy(string runId) => _sqlite.SpentBy(runId);

    public int Begin(JudgeSessionStart start) => Announced(() => _sqlite.Begin(start));

    public void Complete(string runId, int number, JudgeSessionEnd end) =>
        Announced(() => { _sqlite.Complete(runId, number, end); return true; });

    public bool Has(string runId, JudgeMoment moment, int stepId, int attempt) =>
        _sqlite.Has(runId, moment, stepId, attempt);

    public IReadOnlyList<JudgeSession> Of(string runId) => _sqlite.Of(runId);

    public void DropUnfinished() => Announced(() => { _sqlite.DropUnfinished(); return true; });

    /// <summary>Makes a write, then wakes whoever waits for the next one, even when the write threw.</summary>
    private T Announced<T>(Func<T> write)
    {
        try
        {
            return write();
        }
        finally
        {
            Interlocked.Exchange(ref _written, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        }
    }
}
