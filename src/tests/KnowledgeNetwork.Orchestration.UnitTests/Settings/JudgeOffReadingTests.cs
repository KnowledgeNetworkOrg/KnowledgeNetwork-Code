using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Settings;

public sealed class JudgeOffReadingTests
{
    [Theory]
    [InlineData("off")]
    [InlineData("OFF")]
    [InlineData(" Off ")]
    public void PostConfigure_OffInAnyCase_BecomesABlankAgent(string agent)
    {
        var options = new JudgeOptions { Agent = agent };

        new JudgeOffReading().PostConfigure(null, options);

        options.Agent.ShouldBe("");
        JudgePick.From(options).ShouldBeNull();
    }

    [Fact]
    public void PostConfigure_AnotherAgent_IsKept()
    {
        var options = new JudgeOptions { Agent = "claude" };

        new JudgeOffReading().PostConfigure(null, options);

        options.Agent.ShouldBe("claude");
        JudgePick.From(options)!.Agent.ShouldBe("claude");
    }
}
