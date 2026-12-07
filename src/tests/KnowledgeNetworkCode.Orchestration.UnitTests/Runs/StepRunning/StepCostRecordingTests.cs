using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>The one cost row a step writes, built from the run, the step, what ran and what it spent.</summary>
public sealed class StepCostRecordingTests
{
    [Fact]
    public void RecordCost_EveryField_CopiesTheStepsOwnValues()
    {
        var run = RunBuilder.Usual().Build().WithStep(1, step => step with
        {
            Id = 9,
            Name = "Second look",
            Kind = RunStepKind.Review,
            Attempt = 2,
            Origin = RunStepOrigin.ReviewLoop,
            Round = 3,
            Agent = "opencode",
        });

        var ranWith = new StepRanWith
        {
            Program = "opencode 1.2",
            Model = "model-x",
            Effort = "high",
        };

        var usage = new AgentUsage(11, 12, 13, 14, 15, TimeSpan.FromMilliseconds(1600));
        var watched = new WatchedAgent
        {
            Outcome = AgentOutcome.Failed,
            Duration = TimeSpan.FromSeconds(7),
            Turns = 4,
            SizeInDollars = 0.42m,
            Usage = usage,
        };

        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var costs = Substitute.For<IStepCosts>();
        var recording = new StepCostRecording(costs, NullLogger<StepCostRecording>.Instance, time);

        recording.RecordCost(run, 4, run.Steps[1], ranWith, watched);

        costs.Received(1).Record(Arg.Is<StepCost>(cost =>
            cost.RunId == run.Id
            && cost.PositionWhenWritten == 4
            && cost.StepId == 9
            && cost.Attempt == 2
            && cost.Kind == RunStepKind.Review
            && cost.Name == "Second look"
            && cost.Origin == RunStepOrigin.ReviewLoop
            && cost.Round == 3
            && cost.Agent == "opencode"
            && cost.Program == "opencode 1.2"
            && cost.Model == "model-x"
            && cost.Effort == "high"
            && cost.Outcome == AgentOutcome.Failed
            && cost.FinishedAt == time.GetUtcNow()
            && cost.Duration == TimeSpan.FromSeconds(7)
            && cost.Turns == 4
            && cost.SizeInDollars == 0.42m
            && cost.Usage == usage));
    }

    [Fact]
    public void RecordCost_StepNamesNoAgent_TakesTheRuns()
    {
        var run = RunBuilder.Usual()
            .ByAgent("opencode")
            .Build()
            .WithStep(1, step => step with { Agent = null });

        var costs = Substitute.For<IStepCosts>();
        var recording = new StepCostRecording(costs, NullLogger<StepCostRecording>.Instance, TimeProvider.System);

        recording.RecordCost(run, 1, run.Steps[1], RanWith(), Watched());

        costs.Received(1).Record(Arg.Is<StepCost>(cost => cost.Agent == "opencode"));
    }

    [Fact]
    public void RecordCost_StoreThrows_LogsOneWarningAndDoesNotThrow()
    {
        var costs = Substitute.For<IStepCosts>();
        costs.When(store => store.Record(Arg.Any<StepCost>()))
            .Do(_ => throw new InvalidOperationException("the store could not be written"));

        var logger = new RecordingLogger<StepCostRecording>();
        var run = RunBuilder.Usual().Build();
        var recording = new StepCostRecording(costs, logger, TimeProvider.System);

        Should.NotThrow(() => recording.RecordCost(run, 1, run.Steps[1], RanWith(), Watched()));

        logger.Entries.Where(entry => entry.Level == LogLevel.Warning).ShouldHaveSingleItem();
    }

    [Fact]
    public void RecordCost_Cancelled_LetsTheCancellationThrough()
    {
        var costs = Substitute.For<IStepCosts>();
        costs.When(store => store.Record(Arg.Any<StepCost>()))
            .Do(_ => throw new OperationCanceledException());

        var run = RunBuilder.Usual().Build();
        var recording = new StepCostRecording(costs, NullLogger<StepCostRecording>.Instance, TimeProvider.System);

        Should.Throw<OperationCanceledException>(
            () => recording.RecordCost(run, 1, run.Steps[1], RanWith(), Watched()));
    }

    private static StepRanWith RanWith() => new() { Program = "claude-code test" };

    private static WatchedAgent Watched() => new() { Outcome = AgentOutcome.Succeeded };
}
