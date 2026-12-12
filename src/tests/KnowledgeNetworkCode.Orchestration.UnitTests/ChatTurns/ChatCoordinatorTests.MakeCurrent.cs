using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.ChatTurns;

public sealed partial class ChatCoordinatorTests
{
    [Fact]
    public void MakeCurrent_BoardChatSetAside_MakesItCurrent()
    {
        using var built = new ChatCoordinatorBuilder();
        var earlier = built.Store.Start(Board, "claude", "test-model");
        var current = built.Store.Start(Board, "claude", "test-model");

        var result = built.Coordinator.MakeCurrent(earlier.Id);

        result.Done.ShouldBeTrue();
        built.Store.Read(earlier.Id)!.IsCurrent.ShouldBeTrue();
        built.Store.Read(current.Id)!.IsCurrent.ShouldBeFalse();
    }

    [Fact]
    public void MakeCurrent_CardChat_RefusesWithTheSentence()
    {
        using var built = new ChatCoordinatorBuilder();
        var chat = AStoredChat();
        var store = Substitute.For<IChatStore>();

        store.Read(chat.Id).Returns(chat);

        built.WithStore(store);

        var result = built.Coordinator.MakeCurrent(chat.Id);

        result.Done.ShouldBeFalse();
        result.Refused!.Kind.ShouldBe(ChatRefusalKind.NotABoardChat);
        result.Refused.Sentence.ShouldBe("Only a board's chats can be made current again.");
        store.DidNotReceive().MakeCurrent(Arg.Any<string>());
    }

    [Fact]
    public void MakeCurrent_NoSuchChat_RefusesNoSuchChat()
    {
        using var built = new ChatCoordinatorBuilder();

        var result = built.Coordinator.MakeCurrent("00000000");

        result.Done.ShouldBeFalse();
        result.Refused!.Kind.ShouldBe(ChatRefusalKind.NoSuchChat);
        result.Refused.Sentence.ShouldBe("There is no such chat.");
    }

    [Fact]
    public async Task MakeCurrent_CurrentChatWriting_RefusesBusy()
    {
        using var built = new ChatCoordinatorBuilder();
        var earlier = built.Store.Start(Board, "claude", "test-model");
        var current = built.Store.Start(Board, "claude", "test-model");

        built.Agent.Play(
        [
            ScriptedChatAgent.Start(),
            ScriptedChatAgent.Hold(),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "An answer."),
        ]);

        var sent = built.Coordinator.Send(Board, "hello", null).Sent!;

        sent.ChatId.ShouldBe(current.Id);

        await built.Agent.Held.WaitAsync(TestWaits.StuckAfter);

        var result = built.Coordinator.MakeCurrent(earlier.Id);

        result.Done.ShouldBeFalse();
        result.Refused!.Kind.ShouldBe(ChatRefusalKind.Busy);

        built.Agent.LetGo();
        await built.WaitForEndAsync(sent.ChatId);
    }

    [Fact]
    public void MakeCurrent_Always_ForgetsHeldResultsOfTheChatSetAside()
    {
        using var built = new ChatCoordinatorBuilder();
        var earlier = built.Store.Start(Board, "claude", "test-model");
        var current = built.Store.Start(Board, "claude", "test-model");
        var handle = built.Held.Hold("chat-" + current.Id, "a held answer");

        var result = built.Coordinator.MakeCurrent(earlier.Id);

        result.Done.ShouldBeTrue();
        built.Held.Find("chat-" + current.Id, handle).ShouldBeNull();
    }
}
