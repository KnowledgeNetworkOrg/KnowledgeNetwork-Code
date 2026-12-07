using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>One run followed by its one extra ask, folded into what the step keeps (#652).</summary>
public sealed class WatchedAgentTests
{
    [Fact]
    public void ThenAsked_FinishedAsk_TakesTheOutcomesAndKeepsTheFirstRunsWords()
    {
        var first = Run(AgentOutcome.Succeeded, "FIRST-RUN-WORDS");
        var ask = Run(AgentOutcome.Succeeded, "SECOND-RUN-WORDS");

        var both = first.ThenAsked(ask);

        both.Outcome.ShouldBe(ask.Outcome);
        both.Message.ShouldBe("FIRST-RUN-WORDS");
    }

    [Fact]
    public void ThenAsked_AskThatDidNotFinish_KeepsItsOwnWords()
    {
        var first = Run(AgentOutcome.Succeeded, "FIRST-RUN-WORDS");
        var ask = Run(AgentOutcome.Failed, "The agent crashed.");

        var both = first.ThenAsked(ask);

        both.Outcome.ShouldBe(AgentOutcome.Failed);
        both.Message.ShouldBe("The agent crashed.");
    }

    [Fact]
    public void ThenAsked_TwoRuns_AddsDurationsTurnsAndDollars()
    {
        var first = Run(AgentOutcome.Succeeded, "one") with
        {
            Duration = TimeSpan.FromSeconds(2),
            Turns = 3,
            SizeInDollars = 0.1m,
        };
        var ask = Run(AgentOutcome.Succeeded, "two") with
        {
            Duration = TimeSpan.FromSeconds(1),
            Turns = 2,
            SizeInDollars = 0.05m,
        };

        var both = first.ThenAsked(ask);

        both.Duration.ShouldBe(TimeSpan.FromSeconds(3));
        both.Turns.ShouldBe(5);
        both.SizeInDollars.ShouldBe(0.15m);
    }

    [Fact]
    public void ThenAsked_OneRunWithoutADollarFigure_KeepsTheOthers()
    {
        var first = Run(AgentOutcome.Succeeded, "one") with { SizeInDollars = 0.1m };
        var ask = Run(AgentOutcome.Succeeded, "two") with { SizeInDollars = null };

        first.ThenAsked(ask).SizeInDollars.ShouldBe(0.1m);
        Run(AgentOutcome.Succeeded, "one").ThenAsked(ask).SizeInDollars.ShouldBeNull();
    }

    [Fact]
    public void ThenAsked_TwoUsages_AddsEveryUsageFigure()
    {
        var first = Run(AgentOutcome.Succeeded, "one") with
        {
            Usage = new AgentUsage(1, 2, 3, 4, 5, TimeSpan.FromSeconds(6)),
        };
        var ask = Run(AgentOutcome.Succeeded, "two") with
        {
            Usage = new AgentUsage(10, 20, 30, 40, 50, TimeSpan.FromSeconds(60)),
        };

        first.ThenAsked(ask).Usage.ShouldBe(
            new AgentUsage(11, 22, 33, 44, 55, TimeSpan.FromSeconds(66)));
    }

    [Fact]
    public void ThenAsked_OneRunWithoutUsage_KeepsTheOthers()
    {
        var first = Run(AgentOutcome.Succeeded, "one") with
        {
            Usage = new AgentUsage(1, 2, 3, 4, 5, TimeSpan.FromSeconds(6)),
        };
        var ask = Run(AgentOutcome.Succeeded, "two") with { Usage = null };

        first.ThenAsked(ask).Usage.ShouldBe(first.Usage);
        Run(AgentOutcome.Succeeded, "one").ThenAsked(ask).Usage.ShouldBeNull();
    }

    [Fact]
    public void ThenAsked_LaterAllowanceReading_Stands()
    {
        var first = Run(AgentOutcome.Succeeded, "one") with { AllowanceUsed = 0.2 };
        var ask = Run(AgentOutcome.Succeeded, "two") with { AllowanceUsed = 0.4 };

        first.ThenAsked(ask).AllowanceUsed.ShouldBe(0.4);
        first.ThenAsked(ask with { AllowanceUsed = null }).AllowanceUsed.ShouldBe(0.2);
    }

    [Fact]
    public void ThenAsked_Always_BecomesAskedAgain()
    {
        Run(AgentOutcome.Succeeded, "one").ThenAsked(Run(AgentOutcome.Succeeded, "two"))
            .AskedAgain.ShouldBeTrue();
    }

    private static WatchedAgent Run(AgentOutcome outcome, string message) =>
        new() { Outcome = outcome, Message = message };
}
