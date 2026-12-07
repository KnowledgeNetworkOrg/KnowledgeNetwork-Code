using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// Each run's attempt while it is under way in this process, and the guard that lets one person
/// action at a time change a run.
/// </summary>
public sealed class LiveAttempts(IRunStore runs, TimeProvider time)
{
    /// <summary>
    /// Runs being answered, cancelled, retried, resumed, merged or discarded right now.
    /// </summary>
    /// <remarks>
    /// A set rather than a count, because one writer at a time is the whole rule. The entry goes as
    /// soon as the act is done, so a retry after a refused one is not blocked by the one before it.
    /// </remarks>
    private readonly ConcurrentDictionary<string, byte> _writing =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The attempt each run under way in this process is making, by run id.</summary>
    private readonly ConcurrentDictionary<string, LiveAttempt> _attempts =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Each run's background work while it lasts: its pass, and the rest of a cancel that answers
    /// before the work has come to rest.
    /// </summary>
    /// <remarks>
    /// Kept apart from the attempts, because an attempt is forgotten while its last work is still
    /// finishing — a cancel settles it before giving back the writer slot and offering the queue
    /// its room. An entry here goes only once all of its work has finished.
    /// </remarks>
    private readonly ConcurrentDictionary<string, Task> _underWay =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Guards <see cref="_working"/> and <see cref="_idle"/>, which change together.</summary>
    private readonly Lock _counting = new();

    /// <summary>How many pieces of background work, of every run, are under way.</summary>
    private int _working;

    /// <summary>Finished whenever <see cref="_working"/> is nought.</summary>
    private TaskCompletionSource _idle = Finished();

    /// <summary>
    /// How long a merge or a discard waits for an ended run's pass to finish unwinding. A pass
    /// rebuilding its description and telling the board takes a few seconds; one stuck for longer
    /// is refused rather than held.
    /// </summary>
    private static readonly TimeSpan UnwindWait = TimeSpan.FromSeconds(10);

    /// <summary>Makes the run's attempt and records it.</summary>
    internal LiveAttempt Begin(string runId, CancellationToken token) =>
        _attempts[runId] = new LiveAttempt(token);

    /// <summary>Counts a piece of the run's background work as under way until it has finished.</summary>
    internal void Track(string runId, Task work)
    {
        // Counted before anything can finish: work starts inside work that is still under way, so
        // the count rises for the new piece before it falls for the one that started it.
        lock (_counting)
        {
            if (_working++ == 0)
            {
                _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        _ = work.ContinueWith(
            _ =>
            {
                TaskCompletionSource? idle = null;

                lock (_counting)
                {
                    if (--_working == 0)
                    {
                        idle = _idle;
                    }
                }

                idle?.TrySetResult();
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        var underWay = _underWay.AddOrUpdate(
            runId, work, (_, before) => before.IsCompleted ? work : Task.WhenAll(before, work));

        // Only once it has finished, and only when no later work has joined it in the meantime.
        _ = underWay.ContinueWith(
            done => _underWay.TryRemove(new KeyValuePair<string, Task>(runId, done)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>The run's background work under way, or a finished task when it has none.</summary>
    internal Task UnderWay(string runId) =>
        _underWay.TryGetValue(runId, out var work) ? work : Task.CompletedTask;

    /// <summary>
    /// Every run's background work under way, as one task that finishes once none is: never in the
    /// moment one run's pass hands its place to a queued run, which a look run by run could miss.
    /// </summary>
    internal Task AllUnderWay()
    {
        lock (_counting)
        {
            return _idle.Task;
        }
    }

    private static TaskCompletionSource Finished()
    {
        var finished = new TaskCompletionSource();
        finished.SetResult();

        return finished;
    }

    internal bool TryGet(string runId, [MaybeNullWhen(false)] out LiveAttempt attempt) =>
        _attempts.TryGetValue(runId, out attempt);

    // A person's button takes this through RunCoordinator.WithWriterSlotAsync; only Cancel (which
    // hands the slot on) and the queue take it directly.
    /// <summary>Takes the run's one-writer slot, or false when another action holds it.</summary>
    internal bool TryHoldWriter(string runId) => _writing.TryAdd(runId, 0);

    internal void ReleaseWriter(string runId) => _writing.TryRemove(runId, out _);

    /// <summary>
    /// The run's attempt in this process, made afresh when there is none: a run waiting at a
    /// person's step across a restart has lost the one it had.
    /// </summary>
    internal LiveAttempt AttemptFor(string runId, CancellationToken token) =>
        _attempts.GetOrAdd(runId, static (_, stopping) => new LiveAttempt(stopping), token);

    /// <summary>
    /// Disposes an attempt's source once its work is at rest and the run has ended or gone.
    /// </summary>
    /// <remarks>
    /// Never when the coordinator is disposed, and never while a cancel is under way, which settles the
    /// attempt itself. A run waiting at a person's step keeps its attempt, because the answer
    /// carries on under the same token and a cancel there still has to reach it.
    /// </remarks>
    internal void SettleIfEnded(string runId, LiveAttempt attempt)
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
    internal void Settle(string runId, LiveAttempt attempt)
    {
        attempt.Settled = true;
        _attempts.TryRemove(new KeyValuePair<string, LiveAttempt>(runId, attempt));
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
    internal bool PersonCancelled(CancellationToken token, CancellationToken stopping) =>
        token.IsCancellationRequested && !stopping.IsCancellationRequested;

    /// <summary>
    /// Whether an ended run's pass is still unwinding: its failure is recorded, but the draft is not
    /// yet closed nor the board told.
    /// </summary>
    internal bool IsStopping(string id) => _attempts.TryGetValue(id, out var attempt) && !attempt.Work.IsCompleted;

    /// <summary>
    /// Stops an end-of-run judge session and waits for its pass, so a retry, discard or merge does
    /// not meet the run as "still stopping" (ADR-014 §2, decision 4).
    /// </summary>
    internal async Task StopJudgingAsync(string id, CancellationToken stopWaiting, CancellationToken token)
    {
        if (!_attempts.TryGetValue(id, out var attempt))
        {
            return;
        }

        lock (attempt)
        {
            if (!attempt.JudgingAfterEnd || attempt.Settled)
            {
                return;
            }
        }

        try
        {
            attempt.Source.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The pass settled between the check and the cancel, so the session has already ended.
            return;
        }

        await UnwoundAsync(id, stopWaiting, token);
    }

    /// <summary>
    /// Waits for an ended run's pass to unwind, up to <see cref="UnwindWait"/>: a finished run still
    /// rebuilds its description after landing, and a Merge clicked then would otherwise be refused.
    /// </summary>
    internal async Task UnwoundAsync(string id, CancellationToken stopWaiting, CancellationToken token)
    {
        if (!_attempts.TryGetValue(id, out var attempt) || attempt.Work.IsCompleted)
        {
            return;
        }

        using var either = CancellationTokenSource.CreateLinkedTokenSource(stopWaiting, token);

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
}
