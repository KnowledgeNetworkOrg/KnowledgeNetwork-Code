using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace KnowledgeNetwork.Orchestration.Startup;

/// <summary>
/// What the page server is saying, as it says it, to anything that asks.
/// </summary>
/// <remarks>
/// <b>Why this exists at all.</b> The engine is the page server's parent, so the engine is the only
/// thing that can hear it. Showing that output somewhere else used to mean writing it to a file and
/// having a terminal pane follow the file — which worked, but put a file in the middle of a live
/// display and made the pane show every previous session at once, because the file outlives them.
/// Handing the lines out directly removes both problems: a watcher sees this session and nothing
/// else, because there is nothing here that outlives the process.
/// <para>
/// The same shape as <c>IRunEventHub</c>, deliberately — backlog first, then the live tail — with
/// one difference that matters. A watcher that falls behind there is dropped, because a browser tab
/// reconnects on its own and re-reads. A watcher here is a terminal pane that would simply vanish,
/// so it keeps its place and loses its oldest unread lines instead.
/// </para>
/// <para>
/// This is also the piece a desktop shell inherits. Whatever replaces the terminal pane later reads
/// the same stream over the same connection; only the thing drawing it changes.
/// </para>
/// </remarks>
public interface IPageServerOutput
{
    /// <summary>Adds one line, to the backlog and to every watcher attached right now.</summary>
    void Publish(string line);

    /// <summary>
    /// Watches the output: everything said so far, then everything said from here on.
    /// </summary>
    /// <remarks>
    /// Never ends on its own. The page server stopping is reported as a line rather than as the end
    /// of the stream, because a watcher is attached for the life of the engine and the page server
    /// may be restarted underneath it.
    /// </remarks>
    IAsyncEnumerable<string> WatchAsync(CancellationToken cancellationToken = default);

    /// <summary>The last few lines, for quoting in a failure rather than summarising it.</summary>
    string? Recent(int lines);
}

public sealed class PageServerOutput : IPageServerOutput
{
    /// <summary>
    /// How many lines are kept for a watcher that attaches late.
    /// </summary>
    /// <remarks>
    /// A count rather than a size, unlike the run event hub, because these are console lines from a
    /// dev server: a few dozen at startup and then near-silence until something breaks. The number
    /// is chosen to comfortably hold a stack trace from a failed build without holding a whole
    /// day's worth of hot-reload chatter.
    /// </remarks>
    private const int BacklogLines = 500;

    /// <summary>How many unread lines one watcher may be behind before it starts losing the oldest.</summary>
    private const int WatcherQueueCapacity = 1024;

    private readonly object _gate = new();
    private readonly Queue<string> _backlog = new();
    private readonly List<ChannelWriter<string>> _watchers = [];

    public void Publish(string line)
    {
        lock (_gate)
        {
            _backlog.Enqueue(line);

            while (_backlog.Count > BacklogLines)
            {
                _backlog.Dequeue();
            }

            foreach (var watcher in _watchers)
            {
                // Cannot fail: the channel is set to drop its own oldest line when full, so a
                // watcher that has stopped reading costs this publisher nothing and is never
                // disconnected for it.
                watcher.TryWrite(line);
            }
        }
    }

    public async IAsyncEnumerable<string> WatchAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var channel = Channel.CreateBounded<string>(
            new BoundedChannelOptions(WatcherQueueCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,

                // Left off, and said out loud because <see cref="Publish"/> writes while holding
                // the lock above. Allowing a reader's continuation to run inside that write would
                // run it under this object's lock, and anything it touched would be one careless
                // call away from a deadlock.
                AllowSynchronousContinuations = false,
            });

        string[] caughtUp;

        lock (_gate)
        {
            // Snapshotting the backlog and attaching happen together. Apart, a line published
            // between the two would be either shown twice or lost, depending on the order.
            caughtUp = [.. _backlog];
            _watchers.Add(channel.Writer);
        }

        foreach (var line in caughtUp)
        {
            yield return line;
        }

        try
        {
            await foreach (var line in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return line;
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

    public string? Recent(int lines)
    {
        lock (_gate)
        {
            return _backlog.Count == 0
                ? null
                : string.Join(Environment.NewLine, _backlog.TakeLast(lines));
        }
    }
}
