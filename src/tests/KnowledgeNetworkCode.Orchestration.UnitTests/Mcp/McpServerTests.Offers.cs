using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.Mcp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Mcp;

public sealed partial class McpServerTests
{
    [Fact]
    public async Task AnswerAsync_ChatKeyAtABoard_OffersTheBoardChatCommandsAndEveryOtherReadCommand()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();

        using var key = chatKeys.Open("one", "board", _ => { });
        var (server, _) = ChatServer(callers, chatKeys);

        var reply = await server.AnswerAsync(
            $"Bearer {key.Secret}", ToolsList(), CancellationToken.None);
        var names = Tools(reply).Select(tool => tool!["name"]!.GetValue<string>()).ToList();

        names.ShouldContain("chat_only_command");
        names.ShouldContain("echo");
    }

    [Theory]
    [InlineData("application")]
    [InlineData("card")]
    public async Task AnswerAsync_ApplicationOrChatKeyAtACard_DoesNotOfferTheBoardChatCommands(
        string caller)
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();
        using var key = caller == "card" ? chatKeys.Open("one", "card", _ => { }) : null;
        var authorization = caller == "card"
            ? $"Bearer {key!.Secret}"
            : $"Bearer {callers.Make("Claude Code").Secret}";
        var (server, _) = ChatServer(callers, chatKeys);

        var reply = await server.AnswerAsync(authorization, ToolsList(), CancellationToken.None);
        var names = Tools(reply).Select(tool => tool!["name"]!.GetValue<string>()).ToList();

        names.ShouldContain("echo");
        names.ShouldNotContain("chat_only_command");
    }

    [Theory]
    [InlineData("application")]
    [InlineData("card")]
    public async Task AnswerAsync_BoardChatCommandCalledByAnotherCaller_RefusesAsUnknownLogsAndRecordsIt(
        string caller)
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var chatKeys = new ChatKeys();
        var recorded = new List<McpCallMade>();
        var log = new RecordingLogger<McpServer>();
        using var key = caller == "card" ? chatKeys.Open("one", "card", recorded.Add) : null;
        var authorization = caller == "card"
            ? $"Bearer {key!.Secret}"
            : $"Bearer {callers.Make("Claude Code").Secret}";
        var (server, chatOnly) = ChatServer(callers, chatKeys, log);

        var reply = await server.AnswerAsync(
            authorization, ToolsCall("chat_only_command", "{}"), CancellationToken.None);

        RefusalOf(reply)["sentence"]!.GetValue<string>()
            .ShouldBe("There is no command called 'chat_only_command'.");
        ResultOf(reply)["isError"]!.GetValue<bool>().ShouldBeTrue();
        chatOnly.LastCall.ShouldBeNull();
        log.Entries.ShouldContain(entry =>
            entry.Message.Contains("(unknown command)", StringComparison.Ordinal));
        log.Entries.ShouldAllBe(entry =>
            !entry.Message.Contains("chat_only_command", StringComparison.Ordinal));

        if (caller == "card")
        {
            recorded.ShouldBe([new McpCallMade("(unknown command)", Refused: true)]);
        }
        else
        {
            recorded.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task AnswerAsync_BoardChatAskedAboutACard_AnswersFromTheStoredChat()
    {
        using var folder = new TempFolder();
        using var chats = new StoredChats();
        var chat = chats.Start(ChatPlaces.Card("acme/one", 12));
        chats.Exchange(chat, "What blocks this card?", "Two reviews are open.");

        var callers = Callers(folder);
        var chatKeys = new ChatKeys();
        using var key = chatKeys.Open("board-chat", "board", _ => { });
        var held = new HeldResults();
        var catalogue = new CommandCatalogue(
            [
                new WhichChatsWereHeld(chats.Store),
                new WhatWasSaidInThisChat(chats.Store),
                new MoreOfAHeldResult(held),
            ],
            NullLogger<CommandCatalogue>.Instance,
            held);
        var server = new McpServer(catalogue, callers, NullLogger<McpServer>.Instance, chatKeys);

        var list = await server.AnswerAsync(
            $"Bearer {key.Secret}",
            ToolsCall("which_chats_were_held", """{"repository":"acme/one","number":"12"}"""),
            CancellationToken.None);

        FactsOf(list)["chats"]!.AsArray()
            .Select(row => row!["chat"]!.GetValue<string>())
            .ShouldContain(chat);

        var said = await server.AnswerAsync(
            $"Bearer {key.Secret}",
            ToolsCall("what_was_said_in_this_chat", $$"""{"chat":"{{chat}}"}"""),
            CancellationToken.None);

        FactsOf(said)["messages"]!.AsArray()
            .Select(message => message!["text"]!.GetValue<string>())
            .ShouldBe(new[] { "What blocks this card?", "Two reviews are open." });
    }

    private static (McpServer Server, ChatOnlyCommand ChatOnly) ChatServer(
        McpCallers callers,
        ChatKeys chatKeys,
        ILogger<McpServer>? log = null)
    {
        var chatOnly = new ChatOnlyCommand();
        var catalogue = new CommandCatalogue(
            [chatOnly, new EchoCommand()],
            NullLogger<CommandCatalogue>.Instance,
            new HeldResults());

        return (
            new McpServer(catalogue, callers, log ?? NullLogger<McpServer>.Instance, chatKeys),
            chatOnly);
    }

    private sealed class ChatOnlyCommand : ICommand
    {
        public CommandDescription Description { get; } = new(
            "chat_only_command",
            "Offered only to a chat on a board.",
            CommandGroup.Read,
            [],
            ChatPlaces.BoardKind);

        public CommandCall? LastCall { get; private set; }

        public Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken)
        {
            LastCall = call;

            return Task.FromResult(CommandAnswer.Of(new { }));
        }
    }
}
