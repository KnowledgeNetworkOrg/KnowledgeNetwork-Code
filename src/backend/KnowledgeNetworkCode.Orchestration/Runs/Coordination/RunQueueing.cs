using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// Decides whether a new run starts or waits, starts the waiting runs when room appears, and holds
/// the queue while a run that ran out of allowance rests.
/// </summary>
public sealed class RunQueueing(
    IRunStore runs,
    IOptionsMonitor<RunOptions> runOptions,
    TimeProvider time,
    ILogger<RunQueueing> logger) : IDisposable
{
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

    /// <summary>
    /// How many runs may hold a place at once. A limit below 1 read from the file counts as 1: with
    /// none, no run would ever start.
    /// </summary>
    private int RunsAtOnce => Math.Max(1, runOptions.CurrentValue.RunsAtOnce);

    /// <summary>A step whose allowance ending is holding the queue.</summary>
    private sealed record Hold(string RunId, int StepId);

    /// <summary>
    /// The moves that ended the resting run's blocking step and, when that step is a Review, its
    /// round's partner, read once for the positions and attempts that ended them.
    /// </summary>
    /// <remarks>
    /// A resting run makes no move until it is retried, which starts a new attempt, so the moves
    /// read for one ending stay true for as long as that ending stands. Without this, every look at
    /// the queue would read the whole history of every resting run again.
    /// </remarks>
    private sealed record Ending(
        int Position,
        int Attempt,
        int? PartnerPosition,
        int? PartnerAttempt,
        StepMove? Last,
        StepMove? PartnerLast);

    /// <summary>The resting runs' endings already read, by run id.</summary>
    private readonly ConcurrentDictionary<string, Ending> _endings =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a run is stored and has not been started: its Prepare has not begun.</summary>
    internal static bool IsQueued(Run run) => run.State == RunState.Queued;

    /// <summary>Whether a run holds a place under the limit: it has started and not ended.</summary>
    internal static bool HoldsAPlace(Run run) => !IsQueued(run) && !run.State.IsEnded();

    /// <summary>How many stored runs hold a place under the limit.</summary>
    internal static int PlacesTaken(IReadOnlyList<Run> stored) => stored.Count(HoldsAPlace);

    /// <summary>The waiting runs in the order they will start: asked for first, started first.</summary>
    internal static List<Run> QueuedOldestFirst(IReadOnlyList<Run> stored) =>
        [.. stored.Where(IsQueued).OrderBy(run => run.StartedAt).ThenBy(run => run.Id, StringComparer.Ordinal)];

    /// <summary>
    /// The steps holding the queue: a run rests at a step, the move that ended that step or its
    /// round's partner says the allowance ran out, and no person has released the queue since that
    /// move.
    /// </summary>
    /// <remarks>
    /// Read from the moves rather than from the state, because the move is the record that the
    /// allowance, and not the tool stopping, ended it. A round's partner writes its move after the
    /// blocking reviewer's, so the run's last move is not always the one that ended it, and the
    /// partner's allowance move may be the only one. A run retried or discarded stops resting or
    /// stops existing, which is what ends its hold.
    /// </remarks>
    private List<Hold> HoldingRuns(IReadOnlyList<Run> stored)
    {
        var holds = new List<Hold>();
        var resting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var run in stored)
        {
            if (run.State is not (RunState.Failed or RunState.Interrupted or RunState.Paused)
                || run.CurrentPosition is not { } position)
            {
                continue;
            }

            resting.Add(run.Id);

            var ending = EndingFor(run, position);

            var last = ending.Last is { Event: StepEvent.RunOutOfAllowance } endedHere
                ? endedHere
                : ending.PartnerLast is { Event: StepEvent.RunOutOfAllowance } endedThere
                    ? endedThere
                    : null;

            if (last is null)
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

        // A run retried or discarded since is no longer resting, and its ending is forgotten.
        foreach (var id in _endings.Keys)
        {
            if (!resting.Contains(id))
            {
                _endings.TryRemove(id, out _);
            }
        }

        return holds;
    }

    /// <summary>The ending already read for the run's blocking step and its partner, or a fresh read.</summary>
    private Ending EndingFor(Run run, int position)
    {
        var partner = LoopRules.PartnerOf(run, position);
        var attempt = run.Steps[position].Attempt;
        var partnerAttempt = partner is { } partnerAt ? run.Steps[partnerAt].Attempt : (int?)null;

        if (_endings.TryGetValue(run.Id, out var ending)
            && ending.Position == position
            && ending.Attempt == attempt
            && ending.PartnerPosition == partner
            && ending.PartnerAttempt == partnerAttempt)
        {
            return ending;
        }

        var moves = runs.Moves(run.Id);
        var stepId = run.Steps[position].Id;
        var partnerStepId = partner is { } at ? run.Steps[at].Id : (int?)null;

        return _endings[run.Id] = new Ending(
            position,
            attempt,
            partner,
            partnerAttempt,
            moves.LastOrDefault(move => move.StepId == stepId),
            partnerStepId is { } id ? moves.LastOrDefault(move => move.StepId == id) : null);
    }

    /// <summary>Listens for the limit changing, once. Called with <see cref="_queue"/> held.</summary>
    private void WatchLimit(Func<string, bool> tryStartQueued, CancellationToken token) =>
        _limitChanged ??= runOptions.OnChange(_ => StartWaitingRuns(tryStartQueued, token));

    /// <summary>Stores a new run, starting it when there is room and leaving it waiting otherwise.</summary>
    internal Run StartOrQueue(
        Run run,
        Action<string> startFresh,
        Func<string, bool> tryStartQueued,
        CancellationToken token)
    {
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

                startFresh(started.Id);

                return started;
            }

            WatchLimit(tryStartQueued, token);

            queued = runs.Add(run, start: false);

            logger.LogInformation("Run {RunId} waits to start.", queued.Id);
        }

        // The queue is offered its room again on every run that joins it, so one earlier offer that
        // failed or skipped a run cannot leave runs waiting beside free places until a run ends.
        StartWaitingRuns(tryStartQueued, token);

        return runs.Find(queued.Id) ?? queued;
    }

    /// <summary>
    /// Starts the waiting runs there is room for, the longest-waiting first.
    /// </summary>
    /// <remarks>
    /// Asked whenever room may have appeared or a hold may have ended: a pass ending, a cancel, a
    /// release, a discard, the visit after a restart, a retry, a resume, and the limit being raised.
    /// It never throws, because most of those are the tail of other work that must not fail for it.
    /// Each run is started under its one-writer slot, so a cancel cannot land between
    /// the start and the launch; a run a person is cancelling is skipped, and the cancel decides its
    /// fate.
    /// </remarks>
    internal void StartWaitingRuns(Func<string, bool> tryStartQueued, CancellationToken token)
    {
        try
        {
            lock (_queue)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                WatchLimit(tryStartQueued, token);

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

                    if (!tryStartQueued(waiting.Id))
                    {
                        continue;
                    }

                    places++;

                    logger.LogInformation("Run {RunId} leaves the queue.", waiting.Id);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Runs waiting to start could not be looked at");
        }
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

    internal RunQueue Queue()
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

    internal bool ReleaseQueue(Func<string, bool> tryStartQueued, CancellationToken token)
    {
        lock (_queue)
        {
            var holds = HoldingRuns(runs.All());

            if (holds.Count == 0)
            {
                return false;
            }

            var releasedAt = time.GetUtcNow();

            foreach (var hold in holds)
            {
                runs.Update(hold.RunId, current =>
                    PositionOf(current, hold.StepId) is { } position
                        ? current.WithStep(position, step => step with { QueueReleasedAt = releasedAt })
                        : current);
            }
        }

        logger.LogInformation("The queue was released by a person.");

        StartWaitingRuns(tryStartQueued, token);

        return true;
    }

    public void Dispose() => _limitChanged?.Dispose();
}
