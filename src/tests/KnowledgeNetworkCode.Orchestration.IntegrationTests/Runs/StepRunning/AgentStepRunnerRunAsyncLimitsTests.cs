using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncLimitsTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_WorkAfterTheAgentRunsOutOfTime_FailsTheStep()
    {
        using var repository = await TempRepository.NewAsync();

        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new FakeTimeProvider();

        var runner = new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("1. Do it.\nAssumptions: none")),
                new HoldingCommits(repository.Commits, holding))
            .WithTime(clock)
            .Build();

        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();
        var position = Workflow.Default.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Plan);

        var running = runner.RunAsync(run, position, Brief);

        await holding.Task.WaitAsync(TestWaits.StuckAfter);

        clock.Advance(TimeSpan.FromMinutes(30));

        var result = await running.WaitAsync(TestWaits.StuckAfter);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldBe(
            "The work after the agent finished ran out of time after 30 minutes. Retry it to try again.");
        result.Outcome.ShouldBe(AgentOutcome.Failed);
        (result.RanWith?.Program).ShouldBe("claude-code test");
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentTakesLongerThanTheLimit_IsNotCutShort()
    {
        using var repository = await TempRepository.NewAsync();

        var clock = new FakeTimeProvider();

        var agent = new ScriptedAgent(_ =>
        {
            clock.Advance(TimeSpan.FromMinutes(35));

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
            [
                new AgentRunFinished(
                    AgentOutcome.Succeeded,
                    "1. Do it.\nAssumptions: none",
                    TimeSpan.FromMinutes(35),
                    1,
                    0m,
                    "session"),
            ]);
        });

        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithTime(clock)
            .Build();

        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();
        var position = Workflow.Default.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Plan);

        var result = await runner.RunAsync(run, position, Brief).WaitAsync(TestWaits.StuckAfter);

        result.Succeeded.ShouldBeTrue(result.Detail);
    }
}
