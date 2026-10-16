using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

public sealed partial class AgentStepRunnerTests
{
    [NeedsGitFact]
    public async Task RunAsync_RunChoseOpencode_UsesOnlyOpencode()
    {
        using var repository = await TempRepository.NewAsync();

        var claude = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var opencode = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(claude, opencode), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var result = await runner.RunAsync(NewRun(repository.Path) with { Agent = "opencode" }, 1, Brief);

        Assert.True(result.Succeeded);
        Assert.Single(opencode.Prompts);
        Assert.Empty(claude.Prompts);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepNamesItsOwnAgent_UsesThatAgent()
    {
        // The run's default is Claude Code; the plan step overrides it. Proving both agents work in
        // one run is the point of putting the choice on the step.
        using var repository = await TempRepository.NewAsync();

        var claude = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var opencode = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(claude, opencode), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        // Position 1 names opencode; position 2 names none, so it is the run's default, Claude Code.
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Agent = "opencode" },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]),
        };

        await runner.RunAsync(run, 1, Brief);
        await runner.RunAsync(run, 2, Brief);

        Assert.Single(opencode.Prompts);
        Assert.Single(claude.Prompts);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepNamesAModel_PutsItOnTheRequest()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Model = "opus" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]),
        };

        Assert.True((await runner.RunAsync(run, 1, Brief)).Succeeded);
        Assert.Equal("opus", Assert.Single(agent.Requests).Model);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepNamesNoModel_LeavesRequestModelNull()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");

        Assert.True((await Run(repository, agent, RunStepKind.Plan)).Succeeded);
        Assert.Null(Assert.Single(agent.Requests).Model);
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

        Assert.Equal(
            new StepRanWith { Program = "claude-code test", Model = "claude-sonnet-5", Effort = "xhigh" },
            result.RanWith);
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

        var runner = new AgentStepRunner(
            new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Model = "opus" },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]),
        };

        var result = await runner.RunAsync(run, 1, Brief);

        Assert.Equal("opus", result.RanWith?.Model);
    }
}
