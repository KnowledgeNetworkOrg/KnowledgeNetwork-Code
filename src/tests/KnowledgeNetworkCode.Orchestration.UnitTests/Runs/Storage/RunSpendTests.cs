using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Storage;

public sealed class RunSpendTests
{
    [Fact]
    public void Of_RowsWithDollars_SumsThem()
    {
        var spend = RunSpend.Of([Cost(dollars: 0.1m), Cost(dollars: 0.2m)]);

        spend.SizeInDollars.ShouldBe(0.3m);
        spend.Attempts.Count.ShouldBe(2);
        spend.AttemptsWithoutAFigure.ShouldBe(0);
    }

    [Fact]
    public void Of_NoRowHasDollars_GivesNullDollarsNotZero()
    {
        var spend = RunSpend.Of([Cost(), Cost()]);

        spend.SizeInDollars.ShouldBeNull();
        spend.AttemptsWithoutAFigure.ShouldBe(2);
    }

    [Fact]
    public void Of_RowsWithAndWithoutDollars_CountsTheOnesWithout()
    {
        var spend = RunSpend.Of([Cost(dollars: 0.4m), Cost(), Cost()]);

        spend.SizeInDollars.ShouldBe(0.4m);
        spend.AttemptsWithoutAFigure.ShouldBe(2);
    }

    [Fact]
    public void Of_NoRows_GivesAnEmptyTotal()
    {
        var spend = RunSpend.Of([]);

        spend.Attempts.ShouldBeEmpty();
        spend.SizeInDollars.ShouldBeNull();
        spend.AttemptsWithoutAFigure.ShouldBe(0);
        spend.DurationMs.ShouldBeNull();
        spend.Turns.ShouldBeNull();
        spend.Usage.ShouldBeNull();
    }

    [Theory]
    [InlineData(AgentOutcome.Succeeded)]
    [InlineData(AgentOutcome.Failed)]
    [InlineData(AgentOutcome.TimedOut)]
    [InlineData(AgentOutcome.OutOfAllowance)]
    public void Of_AnyOutcome_CountsTheAttempt(AgentOutcome outcome)
    {
        var spend = RunSpend.Of([Cost(outcome: outcome, dollars: 0.42m)]);

        spend.Attempts.ShouldHaveSingleItem().Outcome.ShouldBe(outcome);
        spend.SizeInDollars.ShouldBe(0.42m);
    }

    [Fact]
    public void Of_TokenCountOnlySomeRowsReported_SumsThoseAndLeavesTheOthersNull()
    {
        var spend = RunSpend.Of(
        [
            Cost(usage: new AgentUsage(4, null, null, null, null, null)),
            Cost(usage: new AgentUsage(6, null, 10, null, null, null)),
        ]);

        var usage = spend.Usage.ShouldNotBeNull();

        usage.InputTokens.ShouldBe(10);
        usage.CacheReadTokens.ShouldBe(10);
        usage.OutputTokens.ShouldBeNull();
        usage.CacheWriteTokens.ShouldBeNull();
        usage.ReasoningTokens.ShouldBeNull();
        usage.ModelTime.ShouldBeNull();
    }

    [Fact]
    public void Of_DurationAndTurnsOfZero_ServesThemAsNull()
    {
        var spend = RunSpend.Of([Cost(duration: TimeSpan.Zero, turns: 0)]);

        var attempt = spend.Attempts.ShouldHaveSingleItem();

        attempt.DurationMs.ShouldBeNull();
        attempt.Turns.ShouldBeNull();
        spend.DurationMs.ShouldBeNull();
        spend.Turns.ShouldBeNull();
    }

    private static StepCost Cost(
        AgentOutcome outcome = AgentOutcome.Succeeded,
        decimal? dollars = null,
        int turns = 3,
        TimeSpan? duration = null,
        AgentUsage? usage = null) => new()
    {
        RunId = "a3f21b9c",
        PositionWhenWritten = 1,
        StepId = 3,
        Attempt = 1,
        Kind = RunStepKind.Plan,
        Name = "Plan",
        Origin = RunStepOrigin.Workflow,
        Round = null,
        Agent = "claude",
        Program = "claude-code test",
        Model = "sonnet",
        Effort = null,
        Outcome = outcome,
        FinishedAt = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero),
        Duration = duration ?? TimeSpan.FromSeconds(2),
        Turns = turns,
        SizeInDollars = dollars,
        Usage = usage,
    };
}
