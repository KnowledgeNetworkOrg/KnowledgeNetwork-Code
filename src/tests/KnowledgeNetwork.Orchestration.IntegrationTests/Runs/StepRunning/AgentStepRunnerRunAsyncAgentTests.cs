using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncAgentTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_RunChoseOpencode_UsesOnlyOpencode()
    {
        using var repository = await TempRepository.NewAsync();

        var claude = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var opencode = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(claude, opencode), repository.Commits).Build();

        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).ByAgent("opencode").Build();

        var result = await runner.RunAsync(run, 1, Brief);

        result.Succeeded.ShouldBeTrue();
        opencode.Prompts.ShouldHaveSingleItem();
        claude.Prompts.ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task RunAsync_StepNamesItsOwnAgent_UsesThatAgent()
    {
        // The run's default is Claude Code; the plan step overrides it. Proving both agents work in
        // one run is the point of putting the choice on the step.
        using var repository = await TempRepository.NewAsync();

        var claude = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var opencode = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(claude, opencode), repository.Commits).Build();

        // Position 1 names opencode; position 2 names none, so it is the run's default, Claude Code.
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan().ByAgent("opencode"),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        await runner.RunAsync(run, 1, Brief);
        await runner.RunAsync(run, 2, Brief);

        opencode.Prompts.ShouldHaveSingleItem();
        claude.Prompts.ShouldHaveSingleItem();
    }

    [NeedsGitFact]
    public async Task RunAsync_StepNamesAModel_PutsItOnTheRequest()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits).Build();

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan().UsingModel("opus"),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        (await runner.RunAsync(run, 1, Brief)).Succeeded.ShouldBeTrue();
        agent.Requests.ShouldHaveSingleItem().Model.ShouldBe("opus");
    }

    [NeedsGitFact]
    public async Task RunAsync_StepNamesAnEffort_PutsItOnTheRequestAndRecordsIt()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits).Build();

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan().UsingEffort("max"),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var result = await runner.RunAsync(run, 1, Brief);

        result.Succeeded.ShouldBeTrue();
        agent.Requests.ShouldHaveSingleItem().Effort.ShouldBe("max");
        result.RanWith.ShouldNotBeNull().Effort.ShouldBe("max");
    }

    [NeedsGitFact]
    public async Task RunAsync_StepNamesNoEffort_RecordsTheAgentsConfiguredOne()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = new ScriptedAgent(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
        [
            new AgentRunStarted("sonnet", "session", 3),
            new AgentRunFinished(AgentOutcome.Succeeded, "1. Read the card.\nAssumptions: none", TimeSpan.FromSeconds(2), 3, 0.1m, "session"),
        ]))
        {
            Effort = "xhigh",
        };

        var result = await Run(repository, agent, RunStepKind.Plan);

        result.RanWith.ShouldNotBeNull().Effort.ShouldBe("xhigh");
    }

    [NeedsGitFact]
    public async Task RunAsync_StepNamesNoModel_LeavesRequestModelNull()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");

        (await Run(repository, agent, RunStepKind.Plan)).Succeeded.ShouldBeTrue();
        agent.Requests.ShouldHaveSingleItem().Model.ShouldBeNull();
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentAnnouncesModel_RecordsWhatItRanWith()
    {
        // The model is the one the agent said it was running, not the one asked for, and the program
        // is the same words as the commit's Agent trailer.
        using var repository = await TempRepository.NewAsync();

        var agent = new ScriptedAgent(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
        [
            new AgentRunStarted("claude-sonnet-5", "session", 3),
            new AgentRunFinished(AgentOutcome.Succeeded, "1. Read the card.\nAssumptions: none", TimeSpan.FromSeconds(2), 3, 0.1m, "session"),
        ]))
        {
            Effort = "xhigh",
        };

        var result = await Run(repository, agent, RunStepKind.Plan);

        result.RanWith.ShouldBe(new StepRanWith { Program = "claude-code test", Model = "claude-sonnet-5", Effort = "xhigh" });
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentAnnouncesNoModel_RecordsTheOneItAskedFor()
    {
        // Nothing is invented for a model that was never announced. The step's own choice stands in,
        // rather than a placeholder that the record, the pull request and the board would all print
        // as though the agent had said it.
        using var repository = await TempRepository.NewAsync();

        var agent = new ScriptedAgent(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
        [
            new AgentRunStarted(null, "session", 3),
            new AgentRunFinished(AgentOutcome.Succeeded, "1. Read the card.\nAssumptions: none", TimeSpan.FromSeconds(2), 3, 0.1m, "session"),
        ]));

        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits).Build();

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan().UsingModel("opus"),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var result = await runner.RunAsync(run, 1, Brief);

        (result.RanWith?.Model).ShouldBe("opus");
    }
}
