using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using KnowledgeNetworkCode.Orchestration.Mcp;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using KnowledgeNetworkCode.Orchestration.TestSupport.Conditions;
using KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;
using KnowledgeNetworkCode.Orchestration.TestSupport.Files;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Builders;

/// <summary>
/// A real chat coordinator over a real chat store, engine, hub, keys and MCP server, with only the
/// agent and the run list stood in for.
/// </summary>
/// <remarks>
/// The store is a real one in a throwaway folder so a test can read back what a turn wrote, and
/// the clock is fake so nothing in a test waits on real time.
/// </remarks>
internal sealed class ChatCoordinatorBuilder : IDisposable
{
    private readonly TempFolder _folder = new();

    private readonly DataFolder _data;

    private IChatStore _store;

    public ChatCoordinatorBuilder(string? engineAddress = "http://127.0.0.1:5000")
    {
        _data = DataFolder.Resolve(Path.Combine(_folder.Path, "data"));
        Time = new FakeTimeProvider(new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero));
        Agent = new ScriptedChatAgent().Play(
        [
            ScriptedChatAgent.Start(),
            ScriptedChatAgent.Say("An answer."),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "An answer."),
        ]);
        Engine = new ChatEngine(new TestAgentRegistry(Agent), _data, NullLogger<ChatEngine>.Instance);
        Keys = new ChatKeys();
        Hub = new ChatLiveHub(Time);
        Held = new HeldResults();
        Options = new FixedOptions<ChatOptions>(new ChatOptions { Agent = "claude", Model = "test-model" });
        Buttons = new ButtonServer(NullLogger<ButtonServer>.Instance) { EngineAddress = engineAddress };
        Runs = Substitute.For<IRunCoordinator>();

        Runs.All().Returns([]);

        PlaceLine = new ChatPlaceLine(Runs);
        StoreLog = new RecordingLogger<ChatFileStore>();
        _store = new ChatFileStore(_data.Chats, StoreLog, Time);
        Mcp = new McpServer(
            new CommandCatalogue([new EchoCommand()], NullLogger<CommandCatalogue>.Instance, Held),
            new McpCallers(_data, Time, NullLogger<McpCallers>.Instance),
            NullLogger<McpServer>.Instance,
            Keys);
        Coordinator = Build();
    }

    public FakeTimeProvider Time { get; }

    public ScriptedChatAgent Agent { get; }

    public ChatEngine Engine { get; }

    public ChatKeys Keys { get; }

    public ChatLiveHub Hub { get; }

    public HeldResults Held { get; }

    public FixedOptions<ChatOptions> Options { get; }

    public ButtonServer Buttons { get; }

    public IRunCoordinator Runs { get; }

    public ChatPlaceLine PlaceLine { get; }

    public McpServer Mcp { get; }

    public RecordingLogger<ChatFileStore> StoreLog { get; }

    public RecordingLogger<ChatCoordinator> Log { get; } = new();

    public IChatStore Store => _store;

    public ChatCoordinator Coordinator { get; private set; }

    /// <summary>Swaps the real store for a stand-in that fails on purpose, and rebuilds over it.</summary>
    public ChatCoordinatorBuilder WithStore(IChatStore store)
    {
        Coordinator.Dispose();
        _store = store;
        Coordinator = Build();

        return this;
    }

    /// <summary>Waits on the chat's live feed until its running turn ends, and hands back that event.</summary>
    /// <remarks>
    /// A turn that ended before this watcher started has left the live feed, so the reply the store
    /// kept is the record of how it ended: that is read rather than waited on.
    /// </remarks>
    public async Task<ChatLiveEvent> WaitForEndAsync(string chatId)
    {
        using var stop = new CancellationTokenSource(TestWaits.StuckAfter);

        await foreach (var next in Hub.WatchAsync(chatId, stop.Token))
        {
            if (next.Kind == ChatLiveKind.Ended)
            {
                return next;
            }
        }

        if (Store.Read(chatId) is { } chat
            && chat.Messages.LastOrDefault(message => message.Speaker == ChatSpeaker.Ai) is { } reply
            && EndingOf(reply.ReplyState) is { } outcome)
        {
            return new ChatLiveEvent(
                0, reply.EndedAt ?? reply.SaidAt, reply.Number, ChatLiveKind.Ended, null, null, null, outcome);
        }

        throw new InvalidOperationException(
            $"The chat {chatId} had no turn to watch, so no end came within {TestWaits.StuckAfter.TotalMinutes} minutes.");
    }

    public void Dispose()
    {
        Coordinator.Dispose();
        _folder.Dispose();
    }

    private ChatCoordinator Build() =>
        new(_store, Engine, Keys, Hub, PlaceLine, Options, Buttons, Held, Log);

    private static ChatReplyOutcome? EndingOf(ChatReplyState? state) => state switch
    {
        ChatReplyState.Answered => ChatReplyOutcome.Answered,
        ChatReplyState.Failed => ChatReplyOutcome.Failed,
        ChatReplyState.Stopped => ChatReplyOutcome.Stopped,
        _ => null,
    };

    private sealed class EchoCommand : ICommand
    {
        public CommandDescription Description { get; } = new(
            "echo",
            "Echoes its input.",
            CommandGroup.Read,
            [new CommandInput("text", "The text to echo.", true)]);

        public Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken) =>
            Task.FromResult(CommandAnswer.Of(new { echoed = call.Inputs["text"] }));
    }
}
