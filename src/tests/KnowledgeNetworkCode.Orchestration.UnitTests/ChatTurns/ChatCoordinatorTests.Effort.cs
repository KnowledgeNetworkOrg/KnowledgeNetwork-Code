using KnowledgeNetworkCode.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.ChatTurns;

public sealed partial class ChatCoordinatorTests
{
    [Theory]
    [InlineData("  high ", "high")]
    [InlineData("max", "max")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    public void CurrentEffort_Always_GivesTheSettingTrimmedAndSeesALaterChange(
        string? effort,
        string? expected)
    {
        using var built = new ChatCoordinatorBuilder();

        built.Options.Set(new ChatOptions { Agent = "claude", Model = "test-model", Effort = effort });

        built.Coordinator.CurrentEffort().ShouldBe(expected);

        built.Options.Set(new ChatOptions { Agent = "claude", Model = "test-model", Effort = "  low " });

        built.Coordinator.CurrentEffort().ShouldBe("low");
    }

    [Theory]
    [InlineData("high", "high")]
    [InlineData(" low ", "low")]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    public async Task Send_EffortInTheSettings_SendsItWithTheTurn(string? effort, string? expected)
    {
        using var built = new ChatCoordinatorBuilder();

        built.Options.Set(new ChatOptions { Agent = "claude", Model = "test-model", Effort = effort });

        var sent = built.Coordinator.Send(Card, "hello", null).Sent!;

        await built.WaitForEndAsync(sent.ChatId);

        built.Agent.Turns.Single().Effort.ShouldBe(expected);
    }

    [Fact]
    public async Task Send_EffortChangedBetweenMessages_NextTurnCarriesTheNewOneOnTheSameChat()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Options.Set(new ChatOptions { Agent = "claude", Model = "test-model", Effort = "low" });

        var first = built.Coordinator.Send(Card, "the first words", null).Sent!;

        await built.WaitForEndAsync(first.ChatId);

        built.Options.Set(new ChatOptions { Agent = "claude", Model = "another-model", Effort = "high" });

        var second = built.Coordinator.Send(Card, "the second words", null).Sent!;

        await built.WaitForEndAsync(second.ChatId);

        var turns = built.Agent.Turns;

        turns.Count.ShouldBe(2);
        turns[0].Effort.ShouldBe("low");
        turns[1].Effort.ShouldBe("high");
        turns[1].ResumeSessionId.ShouldBe("session-1");
        turns[1].Model.ShouldBe("test-model");
    }
}
