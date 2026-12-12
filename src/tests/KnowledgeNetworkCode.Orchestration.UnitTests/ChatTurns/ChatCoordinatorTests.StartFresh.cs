using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using KnowledgeNetworkCode.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.ChatTurns;

public sealed partial class ChatCoordinatorTests
{
    [Fact]
    public async Task StartFresh_CardPlaceWithAChat_SetsItAsideAndStartsANewOne()
    {
        using var built = new ChatCoordinatorBuilder();

        var first = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.WaitForEndAsync(first.ChatId);

        built.Options.Set(new ChatOptions { Agent = "claude", Model = "fresh-model" });

        var fresh = built.Coordinator.StartFresh(Card);

        fresh.Refused.ShouldBeNull();
        fresh.Chat.ShouldNotBeNull();

        var old = built.Store.Read(first.ChatId)!;

        old.IsCurrent.ShouldBeFalse();
        old.SetAsideAt.ShouldNotBeNull();

        var current = built.Store.Read(fresh.Chat!.Id)!;

        current.IsCurrent.ShouldBeTrue();
        current.Model.ShouldBe("fresh-model");
        current.Messages.ShouldBeEmpty();
    }

    [Fact]
    public void StartFresh_NoSetting_RefusesAndKeepsTheCurrentChat()
    {
        using var built = new ChatCoordinatorBuilder();
        var existing = built.Store.Start(Card, "claude", "test-model");

        built.Options.Set(new ChatOptions());

        var result = built.Coordinator.StartFresh(Card);

        result.Chat.ShouldBeNull();
        result.Refused!.Kind.ShouldBe(ChatRefusalKind.NoAgent);
        built.Store.FindCurrent(Card)!.Id.ShouldBe(existing.Id);
    }

    [Fact]
    public async Task StartFresh_CurrentChatWriting_RefusesBusy()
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

        var result = built.Coordinator.StartFresh(Card);

        result.Chat.ShouldBeNull();
        result.Refused!.Kind.ShouldBe(ChatRefusalKind.Busy);

        built.Agent.LetGo();
        await built.WaitForEndAsync(sent.ChatId);
    }

    [Fact]
    public void StartFresh_Always_ForgetsTheOldChatsHeldResults()
    {
        using var built = new ChatCoordinatorBuilder();
        var old = built.Store.Start(Card, "claude", "test-model");
        var handle = built.Held.Hold("chat-" + old.Id, "a held answer");

        var fresh = built.Coordinator.StartFresh(Card);

        fresh.Refused.ShouldBeNull();
        built.Held.Find("chat-" + old.Id, handle).ShouldBeNull();
    }
}
