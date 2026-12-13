using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;
using KnowledgeNetworkCode.Orchestration.Mcp;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>
/// Runs a chat's turn in the backend, so it outlives the page that asked for it: the person's
/// message is stored, the agent started, the reply stored as it is written, and any page may
/// watch it live.
/// </summary>
/// <remarks>
/// One turn at a time per chat, and the turn belongs to the backend: a request coming or going
/// never stops one. A turn reads the chat as it stood before the new message, so the session and
/// the earlier messages it is given are the ones that were stored then. The lock covers the
/// check-then-act parts, because without it a new chat could be started in the middle of a send
/// and a turn would run on a chat set aside under it.
/// </remarks>
public sealed class ChatCoordinator(
    IChatStore store,
    ChatEngine engine,
    ChatKeys keys,
    IChatLiveHub hub,
    ChatPlaceLine placeLine,
    IOptionsMonitor<ChatOptions> options,
    ButtonServer buttons,
    HeldResults held,
    ILogger<ChatCoordinator> logger) : IChatCoordinator, IDisposable
{
    private const string NoMessageSentence = "There is no message to send.";

    private const string NoSuchChatSentence = "There is no such chat.";

    private const string BusySentence =
        "This chat is still writing its last reply. Wait for it to finish, or stop it.";

    private const string SetAsideSentence = "That chat was set aside and takes no new message.";

    private const string NoAgentSentence = "No agent is chosen for chat yet. Choose one in settings.";

    private const string NotReadySentence =
        "The tool's commands are not reachable yet, so a chat cannot start. Try again in a moment.";

    private const string CouldNotSaveSentence = "The chat could not be saved on this computer.";

    private const string NotWritingSentence = "No reply is being written.";

    private const string NotABoardChatSentence = "Only a board's chats can be made current again.";

    private const string FaultSentence = "The tool went wrong while answering.";

    private readonly object _gate = new();

    private readonly Dictionary<string, RunningTurn> _running = new(StringComparer.OrdinalIgnoreCase);

    private bool _closing;

    public ChatSetup Setup()
    {
        var chat = options.CurrentValue;
        var agent = chat.Agent?.Trim();
        var model = chat.Model?.Trim();

        if (string.IsNullOrEmpty(agent) || string.IsNullOrEmpty(model))
        {
            return new ChatSetup(null, null, Refusal(ChatRefusalKind.NoAgent));
        }

        return new ChatSetup(agent, model, null);
    }

    public ChatRefusal? CannotSendNow() =>
        buttons.EngineAddress is null ? Refusal(ChatRefusalKind.NotReady) : null;

    public string? CurrentEffort()
    {
        var effort = options.CurrentValue.Effort?.Trim();

        return string.IsNullOrEmpty(effort) ? null : effort;
    }

    public ChatSendResult Send(ChatPlace place, string? message, string? title)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return SendRefused(ChatRefusalKind.NoMessage);
        }

        if (buttons.EngineAddress is null)
        {
            return SendRefused(ChatRefusalKind.NotReady);
        }

        lock (_gate)
        {
            StoredChat chat;

            try
            {
                if (store.FindCurrent(place) is { } current)
                {
                    chat = current;
                }
                else
                {
                    var setup = Setup();

                    if (setup.Agent is null || setup.Model is null)
                    {
                        return SendRefused(ChatRefusalKind.NoAgent);
                    }

                    chat = store.Start(place, setup.Agent, setup.Model);
                }
            }
            catch (Exception ex) when (DiskErrors.Includes(ex))
            {
                return SendRefused(ChatRefusalKind.CouldNotSave);
            }

            if (_running.ContainsKey(chat.Id))
            {
                return SendRefused(ChatRefusalKind.Busy);
            }

            var turn = new RunningTurn();

            _running[chat.Id] = turn;

            var started = false;

            StoredChat before;
            ChatMessage person;
            ChatMessage reply;
            IChatLiveTurn live;

            try
            {
                if (store.Read(chat.Id) is not { } read)
                {
                    return SendRefused(ChatRefusalKind.NoSuchChat);
                }

                before = read;

                try
                {
                    if (store.AddPersonMessage(chat.Id, message) is not { } added)
                    {
                        return SendRefused(ChatRefusalKind.NoSuchChat);
                    }

                    person = added;
                }
                catch (InvalidOperationException)
                {
                    // The store refuses a chat that is no longer the place's current one.
                    return SendRefused(ChatRefusalKind.SetAside);
                }

                try
                {
                    if (store.BeginReply(chat.Id) is not { } begun)
                    {
                        return SendRefused(ChatRefusalKind.NoSuchChat);
                    }

                    reply = begun;
                }
                catch (InvalidOperationException)
                {
                    // The chat was current a moment ago, so the store still holds an old reply of
                    // it open: only a reply whose end could not be written leaves it that way.
                    return SendRefused(ChatRefusalKind.Busy);
                }

                try
                {
                    live = hub.Begin(chat.Id, reply.Number);
                }
                catch (InvalidOperationException)
                {
                    // A feed is still running for this chat, so no watcher can see the reply just
                    // begun: end it here rather than leave the chat writing with nothing to end it.
                    EndBegunReplyFailed(chat.Id, reply.Number);

                    return SendRefused(ChatRefusalKind.Busy);
                }

                _ = Task.Run(() => TurnAsync(place, before, message, title, reply.Number, live, turn));

                started = true;

                return new ChatSendResult(new ChatSent(chat.Id, person.Number, reply.Number), null);
            }
            catch (Exception ex) when (DiskErrors.Includes(ex))
            {
                return SendRefused(ChatRefusalKind.CouldNotSave);
            }
            finally
            {
                if (!started)
                {
                    _running.Remove(chat.Id);
                }
            }
        }
    }

    public ChatStartResult StartFresh(ChatPlace place)
    {
        var setup = Setup();

        if (setup.Agent is null || setup.Model is null)
        {
            return new ChatStartResult(null, setup.CannotStart);
        }

        lock (_gate)
        {
            StoredChat? current;

            try
            {
                current = store.FindCurrent(place);
            }
            catch (Exception ex) when (DiskErrors.Includes(ex))
            {
                return StartRefused(ChatRefusalKind.CouldNotSave);
            }

            if (current is not null && _running.ContainsKey(current.Id))
            {
                return StartRefused(ChatRefusalKind.Busy);
            }

            StoredChat started;

            try
            {
                started = store.Start(place, setup.Agent, setup.Model);
            }
            catch (Exception ex) when (DiskErrors.Includes(ex))
            {
                return StartRefused(ChatRefusalKind.CouldNotSave);
            }

            if (current is not null)
            {
                held.ForgetCaller("chat-" + current.Id);
            }

            return new ChatStartResult(started, null);
        }
    }

    public ChatActionResult Stop(string chatId)
    {
        if (store.Read(chatId) is null)
        {
            return ActionRefused(ChatRefusalKind.NoSuchChat);
        }

        RunningTurn? turn;

        lock (_gate)
        {
            _running.TryGetValue(chatId, out turn);
        }

        if (turn is null)
        {
            return ActionRefused(ChatRefusalKind.NotWriting);
        }

        turn.Cancellation.Cancel();

        return new ChatActionResult(null);
    }

    public ChatActionResult MakeCurrent(string chatId)
    {
        lock (_gate)
        {
            StoredChat chat;

            try
            {
                if (store.Read(chatId) is not { } read)
                {
                    return ActionRefused(ChatRefusalKind.NoSuchChat);
                }

                chat = read;
            }
            catch (Exception ex) when (DiskErrors.Includes(ex))
            {
                return ActionRefused(ChatRefusalKind.CouldNotSave);
            }

            if (!chat.Place.KeepsSessions)
            {
                return ActionRefused(ChatRefusalKind.NotABoardChat);
            }

            StoredChat? current;

            try
            {
                current = store.FindCurrent(chat.Place);
            }
            catch (Exception ex) when (DiskErrors.Includes(ex))
            {
                return ActionRefused(ChatRefusalKind.CouldNotSave);
            }

            if (current is not null && string.Equals(current.Id, chat.Id, StringComparison.OrdinalIgnoreCase))
            {
                return new ChatActionResult(null);
            }

            if (current is not null && _running.ContainsKey(current.Id))
            {
                return ActionRefused(ChatRefusalKind.Busy);
            }

            bool made;

            try
            {
                made = store.MakeCurrent(chat.Id);
            }
            catch (Exception ex) when (DiskErrors.Includes(ex))
            {
                return ActionRefused(ChatRefusalKind.CouldNotSave);
            }

            if (!made)
            {
                return ActionRefused(ChatRefusalKind.NoSuchChat);
            }

            if (current is not null)
            {
                held.ForgetCaller("chat-" + current.Id);
            }

            return new ChatActionResult(null);
        }
    }

    /// <summary>
    /// Marks the coordinator closing first, so no turn writes an end on the way out, then cancels
    /// every running turn. It does not wait for them: each ends its own live feed.
    /// </summary>
    public void Dispose()
    {
        RunningTurn[] turns;

        lock (_gate)
        {
            if (_closing)
            {
                return;
            }

            _closing = true;
            turns = [.. _running.Values];
        }

        foreach (var turn in turns)
        {
            turn.Cancellation.Cancel();
        }
    }

    private async Task TurnAsync(
        ChatPlace place,
        StoredChat before,
        string words,
        string? title,
        int replyNumber,
        IChatLiveTurn live,
        RunningTurn running)
    {
        var chatId = before.Id;
        var token = running.Cancellation.Token;
        var commands = new List<ChatCommandUse>();
        var commandGate = new object();
        var said = new List<string>();
        var outcome = ChatReplyOutcome.Failed;

        logger.LogInformation("Chat {ChatId} turn began at a {PlaceKind} place.", chatId, place.Kind);

        OpenChatKey? key = null;

        try
        {
            key = keys.Open(chatId, place.Kind, call =>
            {
                var result = call.Refused ? ChatCommandResult.Refused : ChatCommandResult.Answered;

                lock (commandGate)
                {
                    commands.Add(new ChatCommandUse(call.Command, result));
                }

                live.CommandCalled(call.Command, result);
            });

            var finished = await ExchangeAsync(before, place, title, words, said, live, key, token);

            if (finished is null)
            {
                outcome = ChatReplyOutcome.Failed;

                store.EndReply(chatId, replyNumber, new ChatReplyEnding
                {
                    Outcome = outcome,
                    Text = Joined(said, FaultSentence),
                    Commands = Snapshot(commands, commandGate),
                });
            }
            else if (finished.Outcome == AgentOutcome.Succeeded)
            {
                outcome = ChatReplyOutcome.Answered;

                store.EndReply(chatId, replyNumber, new ChatReplyEnding
                {
                    Outcome = outcome,
                    Text = said.Count == 0 ? finished.Text : string.Join("\n\n", said),
                    Usage = finished.Usage,
                    SizeInDollars = finished.SizeInDollars,
                    Commands = Snapshot(commands, commandGate),
                });
            }
            else
            {
                outcome = ChatReplyOutcome.Failed;

                store.EndReply(chatId, replyNumber, new ChatReplyEnding
                {
                    Outcome = outcome,
                    Text = Joined(said, finished.Text),
                    Usage = finished.Usage,
                    SizeInDollars = finished.SizeInDollars,
                    Commands = Snapshot(commands, commandGate),
                });
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (!Closing)
            {
                outcome = ChatReplyOutcome.Stopped;

                try
                {
                    store.EndReply(chatId, replyNumber, new ChatReplyEnding
                    {
                        Outcome = outcome,
                        Text = string.Join("\n\n", said),
                        Commands = Snapshot(commands, commandGate),
                    });
                }
                catch (Exception ex)
                {
                    logger.LogError(
                        "Chat {ChatId} could not store the stopped reply: {Fault}.",
                        chatId,
                        ex.GetType().Name);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError("Chat {ChatId} went wrong while answering: {Fault}.", chatId, ex.GetType().Name);
            outcome = ChatReplyOutcome.Failed;

            try
            {
                store.EndReply(chatId, replyNumber, new ChatReplyEnding
                {
                    Outcome = outcome,
                    Text = Joined(said, FaultSentence),
                    Commands = Snapshot(commands, commandGate),
                });
            }
            catch (Exception written)
            {
                logger.LogError(
                    "Chat {ChatId} could not store the failed reply: {Fault}.",
                    chatId,
                    written.GetType().Name);
            }
        }
        finally
        {
            key?.Dispose();

            lock (_gate)
            {
                _running.Remove(chatId);
                live.End(outcome);
            }

            logger.LogInformation("Chat {ChatId} turn ended {Outcome}.", chatId, outcome);
        }
    }

    private async Task<AgentRunFinished?> ExchangeAsync(
        StoredChat chat,
        ChatPlace place,
        string? title,
        string words,
        List<string> said,
        IChatLiveTurn live,
        OpenChatKey key,
        CancellationToken token)
    {
        var resume = string.IsNullOrWhiteSpace(chat.SessionName) ? null : chat.SessionName;
        var retried = false;
        var effort = CurrentEffort();

        while (true)
        {
            var message = resume is null
                ? ChatSentText.Compose(placeLine.Build(place, title), chat.Messages, words)
                : words;

            var request = new ChatRequest
            {
                Model = chat.Model,
                McpAddress = $"{buttons.EngineAddress}/mcp",
                Secret = key.Secret,
                Message = message,
                ResumeSessionId = resume,
                Effort = effort,
            };

            AgentRunFinished? finished = null;
            var lost = false;

            await foreach (var @event in engine.SendAsync(chat.Agent, request, token))
            {
                switch (@event)
                {
                    case AgentRunStarted started:
                        if (!string.IsNullOrWhiteSpace(started.SessionId))
                        {
                            store.SetSession(chat.Id, started.SessionId);
                        }

                        break;

                    case AgentSaid told:
                        if (!string.IsNullOrWhiteSpace(told.Text))
                        {
                            said.Add(told.Text);
                            live.Said(told.Text);
                        }

                        break;

                    case ChatSessionLost:
                        lost = true;
                        logger.LogInformation(
                            "Chat {ChatId} lost its session and starts a new one.", chat.Id);
                        store.SetSession(chat.Id, null);
                        break;

                    case AgentRunFinished ended:
                        if (!string.IsNullOrWhiteSpace(ended.SessionId))
                        {
                            store.SetSession(chat.Id, ended.SessionId);
                        }

                        finished = ended;
                        break;
                }
            }

            if (lost && !retried)
            {
                retried = true;
                resume = null;

                continue;
            }

            return finished;
        }
    }

    private bool Closing
    {
        get
        {
            lock (_gate)
            {
                return _closing;
            }
        }
    }

    private void EndBegunReplyFailed(string chatId, int replyNumber)
    {
        try
        {
            store.EndReply(chatId, replyNumber, new ChatReplyEnding
            {
                Outcome = ChatReplyOutcome.Failed,
                Text = FaultSentence,
            });
        }
        catch (Exception ex)
        {
            logger.LogError(
                "Chat {ChatId} could not end the reply it stopped starting: {Fault}.",
                chatId,
                ex.GetType().Name);
        }
    }

    private static string Joined(List<string> said, string sentence) =>
        said.Count == 0 ? sentence : string.Join("\n\n", said) + "\n\n" + sentence;

    private static IReadOnlyList<ChatCommandUse> Snapshot(List<ChatCommandUse> commands, object gate)
    {
        lock (gate)
        {
            return [.. commands];
        }
    }

    private static ChatRefusal Refusal(ChatRefusalKind kind) => new(kind, SentenceOf(kind));

    private static string SentenceOf(ChatRefusalKind kind) => kind switch
    {
        ChatRefusalKind.NoMessage => NoMessageSentence,
        ChatRefusalKind.NoSuchChat => NoSuchChatSentence,
        ChatRefusalKind.Busy => BusySentence,
        ChatRefusalKind.SetAside => SetAsideSentence,
        ChatRefusalKind.NoAgent => NoAgentSentence,
        ChatRefusalKind.NotReady => NotReadySentence,
        ChatRefusalKind.CouldNotSave => CouldNotSaveSentence,
        ChatRefusalKind.NotWriting => NotWritingSentence,
        _ => NotABoardChatSentence,
    };

    private static ChatSendResult SendRefused(ChatRefusalKind kind) => new(null, Refusal(kind));

    private static ChatStartResult StartRefused(ChatRefusalKind kind) => new(null, Refusal(kind));

    private static ChatActionResult ActionRefused(ChatRefusalKind kind) => new(Refusal(kind));

    private sealed class RunningTurn
    {
        public CancellationTokenSource Cancellation { get; } = new();
    }
}
