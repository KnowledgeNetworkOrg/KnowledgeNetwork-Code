using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.RunModel;

public sealed class JudgePickTests
{
    [Fact]
    public void From_EffortGiven_CopiesItTrimmed()
    {
        var pick = JudgePick.From(new JudgeOptions { Agent = " claude ", Effort = " high " });

        pick.ShouldNotBeNull();
        pick.Effort.ShouldBe("high");
    }

    [Fact]
    public void From_EffortBlank_ReadsAsNull()
    {
        var pick = JudgePick.From(new JudgeOptions { Agent = "claude", Effort = "   " });

        pick.ShouldNotBeNull();
        pick.Effort.ShouldBeNull();
    }
}
