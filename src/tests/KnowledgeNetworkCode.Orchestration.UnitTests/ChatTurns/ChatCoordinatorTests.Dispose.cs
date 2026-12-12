using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.ChatTurns;

public sealed partial class ChatCoordinatorTests
{
    [Fact]
    public async Task Dispose_ReplyWriting_EndsTheTurnWithoutStoringAnEnd()
    {
        using var built = new ChatCoordinatorBuilder();
        string? secret = null;

        built.Agent.Play(
        [
            ScriptedChatAgent.Start(),
            ScriptedChatAgent.Do(turn =>
            {
                secret = turn.Secret;

                return Task.CompletedTask;
            }),
            ScriptedChatAgent.Say("part"),
            ScriptedChatAgent.Hold(),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "ignored"),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        var watcher = built.Hub.WatchAsync(sent.ChatId).GetAsyncEnumerator();

        try
        {
            (await Next(watcher)).Kind.ShouldBe(ChatLiveKind.Began);

            await built.Agent.Held.WaitAsync(TestWaits.StuckAfter);

            built.Coordinator.Dispose();

            await UsedUp(watcher);
        }
        finally
        {
            await Disposed(watcher);
        }

        var reply = LastReply(built.Store.Read(sent.ChatId)!);

        reply.ReplyState.ShouldNotBe(ChatReplyState.Stopped);
        reply.ReplyState.ShouldNotBe(ChatReplyState.Failed);
        reply.ReplyState.ShouldNotBe(ChatReplyState.Answered);
        built.Keys.Find(secret).ShouldBeNull();
    }

    [Fact]
    public async Task Dispose_Always_EndsWatchersAndDropsKeys()
    {
        using var built = new ChatCoordinatorBuilder();
        string? secret = null;

        built.Agent.Play(
        [
            ScriptedChatAgent.Start(),
            ScriptedChatAgent.Do(turn =>
            {
                secret = turn.Secret;

                return Task.CompletedTask;
            }),
            ScriptedChatAgent.Say("part"),
            ScriptedChatAgent.Hold(),
            ScriptedChatAgent.Finish(AgentOutcome.Succeeded, "ignored"),
        ]);

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        var watcher = built.Hub.WatchAsync(sent.ChatId).GetAsyncEnumerator();

        try
        {
            (await Next(watcher)).Kind.ShouldBe(ChatLiveKind.Began);

            await built.Agent.Held.WaitAsync(TestWaits.StuckAfter);

            built.Coordinator.Dispose();

            (await UntilEnded(watcher)).Outcome.ShouldBe(ChatReplyOutcome.Failed);
        }
        finally
        {
            await Disposed(watcher);
        }

        built.Keys.Find(secret).ShouldBeNull();
    }
}
