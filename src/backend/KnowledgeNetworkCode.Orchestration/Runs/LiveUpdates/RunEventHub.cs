using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using KnowledgeNetworkCode.Orchestration.Agents;

namespace KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;

/// <summary>One event from inside a run, with enough on it to place and order it.</summary>
/// <remarks>
/// The <see cref="Sequence"/> is what a reconnecting browser tab de-duplicates on: the backlog is
/// always replayed from the start, so the same event can arrive twice across a reconnect, and the
/// sequence is how a reader tells "already seen" from "new".
/// </remarks>
public sealed record RunPublishedEvent
{
    public required long Sequence { get; init; }

    /// <summary>The name of the step that produced this event.</summary>
    public required string Step { get; init; }

    /// <summary>
    /// Where the step that produced this event sits in the run, counted from 0. Unlike the name,
    /// it tells apart two steps that share one.
    /// </summary>
    public required int Position { get; init; }

    public required DateTimeOffset At { get; init; }

    public required AgentEvent Event { get; init; }
}

/// <summary>
/// Holds each run's recent narration and lets any number of browser tabs watch it.
/// </summary>
/// <remarks>
/// This is module 8 of <c>docs/archive/MODULES_DESIGN.md</c>: an agent's events already flow through this
/// project's own vocabulary (<see cref="AgentEvent"/>) while a step runs, but until this existed
/// only one reader ever saw them — the code deciding whether a step succeeded — and then they were
/// gone. This is the place that keeps them, so a browser tab can catch up on a run already under
/// way and then watch it live.
/// <para>
/// One instance for the whole process, holding one stream per run — see
/// <see cref="OrchestrationServiceCollectionExtensions"/>.
/// </para>
/// </remarks>
public interface IRunEventHub
{
    /// <summary>Publishes one event from a step, into the run's backlog and to every open watcher.</summary>
    void Publish(string runId, int position, string step, AgentEvent @event);

    /// <summary>
    /// How many times <see cref="Publish"/> was called for a run, 0 for one with none. Does not
    /// create a stream for a run that has never published.
    /// </summary>
    long Published(string runId);

    /// <summary>
    /// How many times <see cref="Publish"/> was called for one step of a run, 0 for one that has
    /// published none. Two steps of a round run side by side, so each has its own silence clock.
    /// </summary>
    long Published(string runId, int position);

    /// <summary>
    /// Watches one run: first everything already published — the backlog, for a tab that opens
    /// mid-run — then every event published from here on. Ends on its own, without an exception,
    /// once <see cref="Close"/> is called for this run.
    /// </summary>
    IAsyncEnumerable<RunPublishedEvent> WatchAsync(
        string runId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a run as over. Every watcher currently waiting on it ends there and then, and a tab
    /// that connects afterwards still gets the backlog but no live tail — there will not be one.
    /// </summary>
    /// <remarks>
    /// The backlog is kept, not cleared: a tab opened after a run finished should still be able to
    /// see what happened. <see cref="Forget"/> is what clears it, when the run itself is gone.
    /// </remarks>
    void Close(string runId);

    /// <summary>
    /// Reopens a closed run's stream, so it takes events and live watchers again, keeping its
    /// backlog. Does nothing on a stream that is still open.
    /// </summary>
    /// <remarks>
    /// For a retried run (#74), whose transcript was closed at its ending, and for a run answered
    /// after a restart, which closed every transcript. Watchers the close ended stay ended: the
    /// page watches again when it sees the new attempt.
    /// </remarks>
    void Reopen(string runId);

    /// <summary>Drops everything held for a run — its backlog and any watcher still attached.</summary>
    /// <remarks>Called when the run itself is discarded, so nothing here outlives the run record.</remarks>
    void Forget(string runId);
}

public sealed class RunEventHub(TimeProvider? time = null) : IRunEventHub
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>
    /// How much backlog one run may hold, in an approximation of bytes.
    /// </summary>
    /// <remarks>
    /// Sized against module 8's own measurement: a fourteen-second run produced 42 KB across
    /// sixteen events, two of them 12-13 KB on their own, so a run of any real length produces
    /// megabytes. Bounding by bytes rather than by event count is the point — a handful of long
    /// closing messages should not crowd out thousands of short tool calls, and thousands of short
    /// events should not be capped at a count too low to hold one long one.
    /// </remarks>
    private const long MaxBacklogBytes = 4 * 1024 * 1024;

    /// <summary>
    /// How many events may sit in one watcher's own queue before it is dropped.
    /// </summary>
    /// <remarks>
    /// This is the policy the card asks to be stated rather than defaulted into: a slow watcher is
    /// dropped, not silently starved of events and not allowed to block the publisher. A dropped
    /// connection is not a lost one — server-sent events reconnect on their own, and a reconnect
    /// simply re-reads the backlog.
    /// </remarks>
    private const int WatcherQueueCapacity = 512;

    private readonly ConcurrentDictionary<string, RunStream> _streams =
        new(StringComparer.OrdinalIgnoreCase);

    public void Publish(string runId, int position, string step, AgentEvent @event) =>
        Stream(runId).Publish(position, step, @event);

    public long Published(string runId) =>
        _streams.TryGetValue(runId, out var stream) ? stream.Published : 0;

    public long Published(string runId, int position) =>
        _streams.TryGetValue(runId, out var stream) ? stream.PublishedAt(position) : 0;

    public IAsyncEnumerable<RunPublishedEvent> WatchAsync(
        string runId, CancellationToken cancellationToken = default) =>
        Stream(runId).WatchAsync(cancellationToken);

    public void Close(string runId) => Stream(runId).Close();

    public void Reopen(string runId) => Stream(runId).Reopen();

    public void Forget(string runId)
    {
        if (_streams.TryRemove(runId, out var stream))
        {
            // A watcher still attached at the moment of discard must be told, not merely
            // abandoned — dropping the dictionary entry alone would leave it waiting forever.
            stream.Close();
        }
    }

    /// <summary>
    /// Finds or creates a run's stream.
    /// </summary>
    /// <remarks>
    /// Created on first touch rather than at <c>StartAsync</c>, so nothing here has to know when a
    /// run begins. A watch request for a run that never produces a single event — one that fails at
    /// <c>prepare</c>, say — still gets a stream: an empty one, closed the moment <see cref="Close"/>
    /// runs, so a browser that asks for it is told there is nothing rather than left hanging.
    /// </remarks>
    private RunStream Stream(string runId) =>
        _streams.GetOrAdd(runId, static (_, clock) => new RunStream(clock), _time);

    /// <summary>One run's backlog, and the watchers currently reading it.</summary>
    private sealed class RunStream(TimeProvider time)
    {
        private readonly object _gate = new();
        private readonly List<RunPublishedEvent> _backlog = [];
        private readonly List<ChannelWriter<RunPublishedEvent>> _watchers = [];
        private readonly Dictionary<int, long> _publishedByPosition = [];
        private long _backlogBytes;
        private long _nextSequence = 1;
        private long _published;
        private bool _closed;

        /// <summary>
        /// Every publish the run was given, whether or not the stream was open when it arrived.
        /// </summary>
        /// <remarks>
        /// Raised before the closed check, because a run answered after a restart publishes into a
        /// stream the startup visit closed and its agent is not silent.
        /// </remarks>
        public long Published
        {
            get
            {
                lock (_gate)
                {
                    return _published;
                }
            }
        }

        /// <summary>How many events one step of the run has published.</summary>
        public long PublishedAt(int position)
        {
            lock (_gate)
            {
                return _publishedByPosition.GetValueOrDefault(position);
            }
        }

        public void Publish(int position, string step, AgentEvent @event)
        {
            RunPublishedEvent published;
            List<ChannelWriter<RunPublishedEvent>>? fell = null;

            lock (_gate)
            {
                _published++;
                _publishedByPosition[position] = _publishedByPosition.GetValueOrDefault(position) + 1;

                if (_closed)
                {
                    // Nothing should publish after a run is closed, but a race is better absorbed
                    // than thrown from a background task nobody is positioned to catch.
                    return;
                }

                published = new RunPublishedEvent
                {
                    Sequence = _nextSequence++,
                    Step = step,
                    Position = position,
                    At = time.GetUtcNow(),
                    Event = @event,
                };

                _backlog.Add(published);
                _backlogBytes += EstimateBytes(@event);
                TrimBacklog();

                foreach (var writer in _watchers)
                {
                    if (writer.TryWrite(published))
                    {
                        continue;
                    }

                    // Full: this watcher has fallen behind. Marked for removal here, completed
                    // below — outside the lock, since completing a channel can run continuations
                    // synchronously and nothing that reacts to a watcher ending should do so while
                    // holding this run's gate.
                    (fell ??= []).Add(writer);
                }

                if (fell is not null)
                {
                    foreach (var writer in fell)
                    {
                        _watchers.Remove(writer);
                    }
                }
            }

            if (fell is not null)
            {
                foreach (var writer in fell)
                {
                    writer.TryComplete();
                }
            }
        }

        public async IAsyncEnumerable<RunPublishedEvent> WatchAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var channel = Channel.CreateBounded<RunPublishedEvent>(
                new BoundedChannelOptions(WatcherQueueCapacity)
                {
                    // Irrelevant to correctness — every write below is a non-blocking TryWrite, so
                    // a full channel always fails the write rather than waiting. Named explicitly
                    // anyway, so the drop policy reads as a decision rather than a default.
                    FullMode = BoundedChannelFullMode.Wait,
                    SingleReader = true,
                    SingleWriter = false,
                });

            List<RunPublishedEvent> backlog;
            bool alreadyClosed;

            lock (_gate)
            {
                backlog = [.. _backlog];
                alreadyClosed = _closed;

                if (!alreadyClosed)
                {
                    _watchers.Add(channel.Writer);
                }
            }

            foreach (var item in backlog)
            {
                yield return item;
            }

            if (alreadyClosed)
            {
                // The run ended before this watcher ever connected. It has the whole backlog
                // already; there will never be a live tail to wait for.
                yield break;
            }

            try
            {
                await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken))
                {
                    yield return item;
                }
            }
            finally
            {
                lock (_gate)
                {
                    _watchers.Remove(channel.Writer);
                }
            }
        }

        public void Close()
        {
            List<ChannelWriter<RunPublishedEvent>> watchers;

            lock (_gate)
            {
                if (_closed)
                {
                    return;
                }

                _closed = true;
                watchers = [.. _watchers];
                _watchers.Clear();
            }

            foreach (var writer in watchers)
            {
                writer.TryComplete();
            }
        }

        public void Reopen()
        {
            lock (_gate)
            {
                _closed = false;
            }
        }

        private void TrimBacklog()
        {
            while (_backlogBytes > MaxBacklogBytes && _backlog.Count > 1)
            {
                var oldest = _backlog[0];
                _backlog.RemoveAt(0);
                _backlogBytes -= EstimateBytes(oldest.Event);
            }
        }

        /// <summary>
        /// A rough size for one event, in characters rather than exact UTF-8 bytes.
        /// </summary>
        /// <remarks>
        /// Precision is not the point; keeping a run's backlog from growing without bound while a
        /// long run is under way is. Most of these fields are already capped at a couple of hundred
        /// characters by <c>AgentJson.Shorten</c> before they ever reach here — the one that
        /// is not is the agent's own spoken text, which is exactly the case this bound exists for.
        /// </remarks>
        private static long EstimateBytes(AgentEvent @event) => 64 + @event switch
        {
            AgentRunStarted e => e.Model?.Length ?? 0,
            AgentSaid e => e.Text.Length,
            AgentThought e => e.Text.Length,
            AgentUsedTool e => e.Tool.Length + e.Summary.Length,
            AgentToolReturned e => e.Summary.Length,
            AgentRefused e => e.Reason.Length,
            AgentAllowance => 0,
            AgentTrouble e => e.Reason.Length,
            AgentRunFinished e => e.Text.Length,
            _ => 0,
        };
    }
}
