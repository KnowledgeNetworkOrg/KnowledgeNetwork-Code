using System.Runtime.CompilerServices;
using System.Threading.Channels;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>Holds each chat's running turn and lets any number of pages watch it.</summary>
/// <remarks>
/// A finished turn is dropped, so memory is held only for turns that are running. The two policies
/// follow the run event hub's: a late watcher is replayed the backlog, and a watcher that stops
/// reading is dropped rather than allowed to stall the turn.
/// </remarks>
public sealed class ChatLiveHub : IChatLiveHub
{
    /// <summary>How much <see cref="ChatLiveKind.Said"/> text one turn's backlog keeps.</summary>
    public const int BacklogLimit = 200_000;

    private const int WatcherQueueCapacity = 512;

    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private readonly Dictionary<string, LiveTurn> _turns = new(StringComparer.Ordinal);

    public ChatLiveHub(TimeProvider time)
    {
        _time = time;
    }

    public IChatLiveTurn Begin(string chatId, int reply)
    {
        LiveTurn turn;

        lock (_gate)
        {
            if (_turns.ContainsKey(chatId))
            {
                throw new InvalidOperationException($"The chat {chatId} already has a turn running.");
            }

            turn = new LiveTurn(this, chatId, reply, _time);
            _turns[chatId] = turn;
        }

        turn.Began();

        return turn;
    }

    public async IAsyncEnumerable<ChatLiveEvent> WatchAsync(
        string chatId,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        LiveTurn? turn;

        lock (_gate)
        {
            _turns.TryGetValue(chatId, out turn);
        }

        if (turn is null)
        {
            yield break;
        }

        await foreach (var @event in turn.WatchAsync(cancellationToken))
        {
            yield return @event;
        }
    }

    private void TurnEnded(string chatId, LiveTurn turn)
    {
        lock (_gate)
        {
            if (_turns.TryGetValue(chatId, out var running) && ReferenceEquals(running, turn))
            {
                _turns.Remove(chatId);
            }
        }
    }

    private sealed class LiveTurn : IChatLiveTurn
    {
        private readonly ChatLiveHub _hub;
        private readonly string _chatId;
        private readonly int _reply;
        private readonly TimeProvider _time;
        private readonly object _gate = new();
        private readonly List<ChatLiveEvent> _backlog = [];
        private readonly List<ChannelWriter<ChatLiveEvent>> _watchers = [];
        private int _nextSequence = 1;
        private int _saidCharacters;
        private bool _ended;

        public LiveTurn(ChatLiveHub hub, string chatId, int reply, TimeProvider time)
        {
            _hub = hub;
            _chatId = chatId;
            _reply = reply;
            _time = time;
        }

        public void Began() => Publish(ChatLiveKind.Began, null, null, null, null);

        public void Said(string text) => Publish(ChatLiveKind.Said, text, null, null, null);

        public void CommandCalled(string command, ChatCommandResult result) =>
            Publish(ChatLiveKind.CommandCalled, null, command, result, null);

        public void End(ChatReplyOutcome outcome) =>
            Publish(ChatLiveKind.Ended, null, null, null, outcome, ends: true);

        public async IAsyncEnumerable<ChatLiveEvent> WatchAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var channel = Channel.CreateBounded<ChatLiveEvent>(
                new BoundedChannelOptions(WatcherQueueCapacity)
                {
                    // Every write to a watcher is a non-blocking TryWrite, so a full queue always
                    // drops the watcher rather than making the turn wait.
                    FullMode = BoundedChannelFullMode.Wait,
                    SingleReader = true,
                    SingleWriter = false,
                });

            List<ChatLiveEvent> backlog;
            bool alreadyEnded;

            lock (_gate)
            {
                backlog = [.. _backlog];
                alreadyEnded = _ended;

                if (!alreadyEnded)
                {
                    _watchers.Add(channel.Writer);
                }
            }

            try
            {
                foreach (var item in backlog)
                {
                    yield return item;
                }

                if (alreadyEnded)
                {
                    yield break;
                }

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

        private void Publish(
            ChatLiveKind kind,
            string? text,
            string? command,
            ChatCommandResult? result,
            ChatReplyOutcome? outcome,
            bool ends = false)
        {
            List<ChannelWriter<ChatLiveEvent>>? fell = null;
            List<ChannelWriter<ChatLiveEvent>>? ending = null;

            lock (_gate)
            {
                if (_ended)
                {
                    return;
                }

                var published = new ChatLiveEvent(
                    _nextSequence++, _time.GetUtcNow(), _reply, kind, text, command, result, outcome);

                _backlog.Add(published);

                if (kind == ChatLiveKind.Said)
                {
                    _saidCharacters += text?.Length ?? 0;
                    TrimBacklog();
                }

                foreach (var writer in _watchers)
                {
                    if (writer.TryWrite(published))
                    {
                        continue;
                    }

                    (fell ??= []).Add(writer);
                }

                if (fell is not null)
                {
                    foreach (var writer in fell)
                    {
                        _watchers.Remove(writer);
                    }
                }

                if (ends)
                {
                    _ended = true;
                    ending = [.. _watchers];
                    _watchers.Clear();
                }
            }

            if (fell is not null)
            {
                foreach (var writer in fell)
                {
                    writer.TryComplete();
                }
            }

            if (ending is not null)
            {
                foreach (var writer in ending)
                {
                    writer.TryComplete();
                }

                _hub.TurnEnded(_chatId, this);
            }
        }

        private void TrimBacklog()
        {
            while (_saidCharacters > BacklogLimit)
            {
                var oldest = _backlog.FindIndex(item => item.Kind == ChatLiveKind.Said);
                var newest = _backlog.FindLastIndex(item => item.Kind == ChatLiveKind.Said);

                // The newest Said is always kept, however long it is: the page reads the whole
                // reply from the store after the turn ends.
                if (oldest < 0 || oldest == newest)
                {
                    return;
                }

                _saidCharacters -= _backlog[oldest].Text?.Length ?? 0;
                _backlog.RemoveAt(oldest);
            }
        }
    }
}
