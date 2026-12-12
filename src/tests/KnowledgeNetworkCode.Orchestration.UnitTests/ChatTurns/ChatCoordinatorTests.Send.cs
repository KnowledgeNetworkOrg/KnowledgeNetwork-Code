using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using KnowledgeNetworkCode.Orchestration.Settings;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.ChatTurns;

public sealed partial class ChatCoordinatorTests
{
    [Fact]
    public void Send_BlankMessage_RefusesAndStoresNothing()
    {
        using var built = new ChatCoordinatorBuilder();

        var result = built.Coordinator.Send(Card, "   ", null);

        result.Sent.ShouldBeNull();
        result.Refused!.Kind.ShouldBe(ChatRefusalKind.NoMessage);
        result.Refused.Sentence.ShouldBe("There is no message to send.");
        built.Store.List(Card).ShouldBeEmpty();
        built.Agent.Turns.ShouldBeEmpty();
    }

    [Fact]
    public void Send_NoCurrentChatAndNoSetting_RefusesAndStartsNoChat()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Options.Set(new ChatOptions());

        var result = built.Coordinator.Send(Card, "hello", null);

        result.Sent.ShouldBeNull();
        result.Refused!.Kind.ShouldBe(ChatRefusalKind.NoAgent);
        result.Refused.Sentence.ShouldBe("No agent is chosen for chat yet. Choose one in settings.");
        built.Store.List(Card).ShouldBeEmpty();
        built.Agent.Turns.ShouldBeEmpty();
    }

    [Fact]
    public void Send_EngineAddressUnknown_RefusesNotReadyAndStoresNothing()
    {
        using var built = new ChatCoordinatorBuilder(engineAddress: null);

        var result = built.Coordinator.Send(Card, "hello", null);

        result.Sent.ShouldBeNull();
        result.Refused!.Kind.ShouldBe(ChatRefusalKind.NotReady);
        result.Refused.Sentence.ShouldBe(
            "The tool's commands are not reachable yet, so a chat cannot start. Try again in a moment.");
        built.Store.List(Card).ShouldBeEmpty();
        built.Agent.Turns.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("set-aside", ChatRefusalKind.SetAside)]
    [InlineData("missing", ChatRefusalKind.NoSuchChat)]
    [InlineData("busy", ChatRefusalKind.Busy)]
    public void Send_StoreRefusesTheChat_RefusesWithTheMatchingSentence(
        string fault,
        ChatRefusalKind expected)
    {
        using var built = new ChatCoordinatorBuilder();
        var chat = AStoredChat();
        var store = Substitute.For<IChatStore>();
        var first = true;

        store.FindCurrent(Card).Returns(chat);
        store.Read(chat.Id).Returns(chat);
        store.AddPersonMessage(chat.Id, Arg.Any<string>()).Returns<ChatMessage?>(_ =>
        {
            if (fault == "set-aside" && first)
            {
                first = false;
                throw new InvalidOperationException("The chat was set aside.");
            }

            if (fault == "missing" && first)
            {
                first = false;
                return null;
            }

            return Person("hello");
        });
        store.BeginReply(chat.Id).Returns<ChatMessage?>(_ =>
        {
            if (fault == "busy" && first)
            {
                first = false;
                throw new InvalidOperationException("The chat is still writing a reply.");
            }

            return Reply();
        });

        built.WithStore(store);

        var result = built.Coordinator.Send(Card, "hello", null);

        result.Sent.ShouldBeNull();
        result.Refused!.Kind.ShouldBe(expected);

        if (fault == "busy")
        {
            store.Received(1).AddPersonMessage(chat.Id, "hello");
        }

        // The running-turn entry must be free again, or the chat would answer Busy forever.
        built.Coordinator.Send(Card, "again", null).Refused?.Kind.ShouldNotBe(ChatRefusalKind.Busy);
    }

    [Theory]
    [InlineData("start")]
    [InlineData("add")]
    public void Send_StoreCannotWrite_RefusesCouldNotSave(string fault)
    {
        using var built = new ChatCoordinatorBuilder();
        var chat = AStoredChat();
        var store = Substitute.For<IChatStore>();

        if (fault == "start")
        {
            store.FindCurrent(Card).Returns((StoredChat?)null);
            store.Start(Card, "claude", "test-model")
                .Returns<StoredChat>(_ => throw new IOException("The disk is full."));
        }
        else
        {
            store.FindCurrent(Card).Returns(chat);
            store.Read(chat.Id).Returns(chat);
            store.AddPersonMessage(chat.Id, Arg.Any<string>())
                .Returns<ChatMessage?>(_ => throw new IOException("The disk is full."));
        }

        built.WithStore(store);

        var result = built.Coordinator.Send(Card, "the made-up message", null);

        result.Sent.ShouldBeNull();
        result.Refused!.Kind.ShouldBe(ChatRefusalKind.CouldNotSave);
        result.Refused.Sentence.ShouldBe("The chat could not be saved on this computer.");
        built.Log.Entries.ShouldAllBe(entry =>
            !entry.Message.Contains("the made-up message", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Send_ReplyStillWriting_RefusesBusyAndAddsNoMessage()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            ScriptedChatAgent.Start(),
            ScriptedChatAgent.Say("part"),
            ScriptedChatAgent.Hold(),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "part"),
        ]);

        var sent = built.Coordinator.Send(Card, "the first words", null).Sent!;

        await built.Agent.Held.WaitAsync(TestWaits.StuckAfter);

        var refused = built.Coordinator.Send(Card, "the second words", null);

        refused.Refused!.Kind.ShouldBe(ChatRefusalKind.Busy);
        built.Store.Read(sent.ChatId)!.Messages
            .Count(message => message.Speaker == ChatSpeaker.Person)
            .ShouldBe(1);

        built.Agent.LetGo();
        await built.WaitForEndAsync(sent.ChatId);
    }

    [Fact]
    public async Task Send_NoChatYet_StartsOneWithTheSettingsAgentAndModel()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Options.Set(new ChatOptions { Agent = "claude", Model = "chosen-model" });

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        var chat = built.Store.FindCurrent(Card)!;

        chat.Id.ShouldBe(sent.ChatId);
        chat.Agent.ShouldBe("claude");
        chat.Model.ShouldBe("chosen-model");
        built.Agent.Turns.Single().Model.ShouldBe("chosen-model");
    }

    [Fact]
    public async Task Send_CurrentChatExists_UsesItsOwnAgentAndModel()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Store.Start(Card, "claude", "first-model");
        built.Options.Set(new ChatOptions { Agent = "opencode", Model = "second-model" });

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        built.Agent.Turns.Single().Model.ShouldBe("first-model");
        built.Store.Read(sent.ChatId)!.Model.ShouldBe("first-model");
    }

    [Fact]
    public async Task Send_Always_ReturnsAtOnceWithTheMessageNumbers()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            ScriptedChatAgent.Start(),
            ScriptedChatAgent.Hold(),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "An answer."),
        ]);

        var sending = Task.Run(() => built.Coordinator.Send(Card, "hello", null));

        await built.Agent.Held.WaitAsync(TestWaits.StuckAfter);

        sending.IsCompleted.ShouldBeTrue();

        var sent = (await sending.WaitAsync(TestWaits.StuckAfter)).Sent!;

        sent.PersonMessage.ShouldBe(1);
        sent.Reply.ShouldBe(2);

        built.Agent.LetGo();
        await built.WaitForEndAsync(sent.ChatId);
    }

    [Fact]
    public async Task Send_AgentStillWorking_ShowsTheReplyAsWriting()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            ScriptedChatAgent.Start(),
            ScriptedChatAgent.Hold(),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "An answer."),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.Agent.Held.WaitAsync(TestWaits.StuckAfter);

        LastReply(built.Store.Read(sent.ChatId)!).ReplyState.ShouldBe(ChatReplyState.Writing);

        built.Agent.LetGo();
        await built.WaitForEndAsync(sent.ChatId);
    }
}
