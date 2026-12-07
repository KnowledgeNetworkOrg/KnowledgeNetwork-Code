using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

/// <summary>How a reviewer signs its review: the model and effort the step ran with.</summary>
public sealed class RunAgentsTests
{
    [Fact]
    public void Signature_StepRanOpusAtHigh_JoinsModelAndEffort()
    {
        var step = StepBuilder.Review().Build() with
        {
            RanWith = new StepRanWith { Program = "claude-code 2.1.269", Model = "opus", Effort = "high" },
        };

        RunAgents.Signature(step).ShouldBe("opus-high");
    }

    [Fact]
    public void Signature_StepRanWithNoEffort_IsTheModelAlone()
    {
        var step = StepBuilder.Review().Build() with
        {
            RanWith = new StepRanWith { Program = "opencode 1.4.2", Model = "opencode-go/deepseek-v4.1-flash" },
        };

        RunAgents.Signature(step).ShouldBe("opencode-go/deepseek-v4.1-flash");
    }

    [Fact]
    public void Signature_StepRanWithABlankEffort_IsTheModelAlone()
    {
        var step = StepBuilder.Review().Build() with
        {
            RanWith = new StepRanWith { Program = "opencode 1.4.2", Model = "deepseek", Effort = " " },
        };

        RunAgents.Signature(step).ShouldBe("deepseek");
    }

    [Fact]
    public void Signature_StepHasNotRun_UsesTheModelAndEffortItAskedFor()
    {
        var step = StepBuilder.Review().UsingModel("opus").UsingEffort("high").Build();

        RunAgents.Signature(step).ShouldBe("opus-high");
    }

    [Fact]
    public void Signature_StepHasNotRunAndAskedForNoEffort_IsTheModelAlone()
    {
        var step = StepBuilder.Review().UsingModel("opus").Build();

        RunAgents.Signature(step).ShouldBe("opus");
    }

    [Fact]
    public void Signature_StepRanWithNoModelButAskedForOne_UsesTheModelItAskedFor()
    {
        var step = StepBuilder.Review().UsingModel("opus").Build() with
        {
            RanWith = new StepRanWith { Program = "claude-code 2.1.269", Effort = "high" },
        };

        RunAgents.Signature(step).ShouldBe("opus-high");
    }

    [Fact]
    public void Signature_NoModelIsKnown_SaysUnknown()
    {
        RunAgents.Signature(StepBuilder.Review().Build()).ShouldBe("unknown");
    }
}
