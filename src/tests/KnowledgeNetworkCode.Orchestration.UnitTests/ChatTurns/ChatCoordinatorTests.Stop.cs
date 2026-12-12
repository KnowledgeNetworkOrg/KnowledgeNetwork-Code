using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.ChatTurns;

public sealed partial class ChatCoordinatorTests
{
    [Fact]
    public async Task Stop_ReplyWriting_EndsItStoppedWithWhatWasSaid()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Agent.Play(
        [
            ScriptedChatAgent.Start(),
            ScriptedChatAgent.Say("said so far"),
            ScriptedChatAgent.Hold(),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "ignored"),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.Agent.Held.WaitAsync(TestWaits.StuckAfter);

        var watcher = built.Hub.WatchAsync(sent.ChatId).GetAsyncEnumerator();

        try
        {
            var seen = await ReadNext(watcher, 2);

            seen.Select(item => item.Kind).ShouldBe([ChatLiveKind.Began, ChatLiveKind.Said]);

            built.Coordinator.Stop(sent.ChatId).Done.ShouldBeTrue();

            (await UntilEnded(watcher)).Outcome.ShouldBe(ChatReplyOutcome.Stopped);
        }
        finally
        {
            await Disposed(watcher);
        }

        var reply = LastReply(built.Store.Read(sent.ChatId)!);

        reply.ReplyState.ShouldBe(ChatReplyState.Stopped);
        reply.Text.ShouldBe("said so far");
    }

    [Fact]
    public void Stop_NothingWriting_RefusesNotWriting()
    {
        using var built = new ChatCoordinatorBuilder();
        var chat = built.Store.Start(Card, "claude", "test-model");

        var result = built.Coordinator.Stop(chat.Id);

        result.Done.ShouldBeFalse();
        result.Refused!.Kind.ShouldBe(ChatRefusalKind.NotWriting);
        result.Refused.Sentence.ShouldBe("No reply is being written.");
    }

    [Fact]
    public void Stop_NoSuchChat_RefusesNoSuchChat()
    {
        using var built = new ChatCoordinatorBuilder();

        var result = built.Coordinator.Stop("00000000");

        result.Done.ShouldBeFalse();
        result.Refused!.Kind.ShouldBe(ChatRefusalKind.NoSuchChat);
        result.Refused.Sentence.ShouldBe("There is no such chat.");
    }
}
