using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncAgentTests : AgentStepRunnerTestsBase
{
    [NeedsGitFactTheory]
    [InlineData("opencode", null, "opencode")]
    [InlineData("claude", "opencode", "opencode")]
    [InlineData("opencode", "claude", "claude")]
    public async Task RunAsync_RunAndStepChooseAnAgent_SendsTheChosenOneThePrompt(
        string runAgent,
        string? stepAgent,
        string chosen)
    {
        using var repository = await TempRepository.NewAsync();

        var claude = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var opencode = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(claude, opencode), repository.Commits).Build();

        var plan = StepBuilder.Plan();

        if (stepAgent is not null)
        {
            plan = plan.ByAgent(stepAgent);
        }

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                plan,
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .ByAgent(runAgent)
            .Build();

        var result = await runner.RunAsync(run, 1, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);

        var sent = chosen == "opencode" ? opencode : claude;
        var notSent = chosen == "opencode" ? claude : opencode;

        sent.Prompts.ShouldHaveSingleItem();
        notSent.Prompts.ShouldBeEmpty();
    }

    [NeedsGitFactTheory]
    [InlineData("opus", null, null, null, "opus", null, "opus", null)]
    [InlineData(null, "max", "announced-model", null, null, "max", "announced-model", "max")]
    [InlineData(null, null, "claude-sonnet-5", "xhigh", null, null, "claude-sonnet-5", "xhigh")]
    [InlineData(null, null, null, null, null, null, null, null)]
    [InlineData("opus", "max", "claude-sonnet-5", "xhigh", "opus", "max", "claude-sonnet-5", "max")]
    public async Task RunAsync_StepChoice_ReachesTheRequestAndTheRecord(
        string? stepModel,
        string? stepEffort,
        string? announcedModel,
        string? agentEffort,
        string? requestModel,
        string? requestEffort,
        string? recordedModel,
        string? recordedEffort)
    {
        using var repository = await TempRepository.NewAsync();

        var agent = Announcing(announcedModel, agentEffort);
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits).Build();

        var plan = StepBuilder.Plan();

        if (stepModel is not null)
        {
            plan = plan.UsingModel(stepModel);
        }

        if (stepEffort is not null)
        {
            plan = plan.UsingEffort(stepEffort);
        }

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                plan,
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var result = await runner.RunAsync(run, 1, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);

        var request = agent.Requests.ShouldHaveSingleItem();

        request.Model.ShouldBe(requestModel);
        request.Effort.ShouldBe(requestEffort);
        result.RanWith.ShouldBe(new StepRanWith
        {
            Program = "claude-code test",
            Model = recordedModel,
            Effort = recordedEffort,
        });
    }

    [NeedsGitFactTheory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(200_000)]
    public async Task RunAsync_StepCompactAt_ReachesTheRequest(int? compactAt)
    {
        using var repository = await TempRepository.NewAsync();

        var agent = Announcing(null, null);
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits).Build();

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan().CompactingAt(compactAt),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var result = await runner.RunAsync(run, 1, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);
        agent.Requests.ShouldHaveSingleItem().CompactAt.ShouldBe(compactAt);
    }

    private static ScriptedAgent Announcing(string? model, string? effort) =>
        new(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
        [
            new AgentRunStarted(model, "session", 3),
            new AgentRunFinished(
                AgentOutcome.Succeeded,
                "1. Read the card.\nAssumptions: none",
                TimeSpan.FromSeconds(2),
                3,
                0.1m,
                "session"),
        ]))
        {
            Effort = effort,
        };
}
