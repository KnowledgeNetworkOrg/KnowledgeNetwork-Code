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
    public async Task RunAsync_StepSucceeds_PushesBranch()
    {
        using var repository = await TempOriginRepository.NewAsync("run/31-the-agent-steps-0badcafe");

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var run = NewRun(repository.Directory) with { Branch = repository.Branch };
        var result = await runner.RunAsync(run, 1, Brief);

        Assert.True(result.Succeeded);
        Assert.True(
            await repository.OriginHasBranchAsync(repository.Branch), "the branch never reached the remote");
    }

    [NeedsGitFact]
    public async Task RunAsync_StepFails_PushesBranch()
    {
        using var repository = await TempOriginRepository.NewAsync("run/31-the-agent-steps-0badcafe");

        var agent = ScriptedAgent.Saying("I have made all the required changes.");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var run = NewRun(repository.Directory) with { Branch = repository.Branch };
        var result = await runner.RunAsync(run, 2, Brief);

        Assert.False(result.Succeeded);
        Assert.True(
            await repository.OriginHasBranchAsync(repository.Branch),
            "a failed step's commit never reached the remote");
    }

    [NeedsGitFact]
    public async Task RunAsync_PushFails_SucceedsAndLogsWarning()
    {
        // The working copy here has no remote at all, the way it would if the network were the
        // one thing not to cooperate. Either way the step's own result must not change.
        using var repository = await TempRepository.NewAsync();
        var pushLog = new RecordingLogger<StepCommits>();
        var commits = new StepCommits(repository.Git, pushLog);

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunner(new TestAgentRegistry(agent), commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var result = await runner.RunAsync(NewRun(repository.Path), 1, Brief);

        Assert.True(result.Succeeded);
        Assert.Contains("plan", result.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(pushLog.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [NeedsGitFact]
    public async Task RunAsync_CancelledAsTheAgentFinishes_StillCommitsTheStep()
    {
        // Git cut off part-way would hold the index lock the cancel's own commit needs.
        using var repository = await TempRepository.NewAsync();
        using var cancel = new CancellationTokenSource();

        var agent = new ScriptedAgent(_ =>
        {
            cancel.Cancel();

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
            [
                new AgentRunFinished(
                    AgentOutcome.Succeeded, "1. Read the card.\nAssumptions: none", TimeSpan.FromSeconds(2), 3, 0.1m, "session"),
            ]);
        });

        var result = await Runner(repository, agent).RunAsync(NewRun(repository.Path), 1, Brief, cancel.Token);

        Assert.True(result.Succeeded);
        Assert.Equal(await repository.Commits.HeadAsync(repository.Path), result.Commit);
        Assert.Equal("succeeded", (await repository.TrailersOfHeadAsync())["Outcome"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_TwoCheckSteps_CommitsEachPosition()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("PASS\ndotnet test");
        var runner = new AgentStepRunner(new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var run = NewRun(repository.Path) with { Steps = Workflow.NewSteps(Kinds(
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Check, RunStepKind.Check, RunStepKind.Land)) };

        Assert.True((await runner.RunAsync(run, 2, Brief)).Succeeded);
        var first = await repository.TrailersOfHeadAsync();

        Assert.True((await runner.RunAsync(run, 3, Brief)).Succeeded);
        var second = await repository.TrailersOfHeadAsync();

        Assert.Equal("check", first["Step"]);
        Assert.Equal("3", first["Step-Id"]);
        Assert.Equal("2", first["Step-Position"]);
        Assert.Equal("check", second["Step"]);
        Assert.Equal("4", second["Step-Id"]);
        Assert.Equal("3", second["Step-Position"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepSucceeds_RecordCarriesNoSentence()
    {
        // A succeeded step's sentence is produced by the very commit that carries the record, so the
        // record inside that commit still has no sentence: the next step's rebuild fills it in.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying("1. Read the card."), RunStepKind.Plan);

        Assert.True(result.Succeeded);
        Assert.Contains("Read the card and wrote a plan", result.Detail);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.DoesNotContain("Read the card and wrote a plan", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckGoesRound_RecordCarriesNoSentence()
    {
        // A Check the loop sends round has not ended the run, so its sentence is the next rebuild's
        // to write, not a failure's.
        using var repository = await TempRepository.NewAsync();

        await Run(repository, ScriptedAgent.Saying("FAIL\nReaderTests fails."), RunStepKind.Check);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.DoesNotContain("ReaderTests fails", page.StandardOutput);
        Assert.DoesNotContain("The check step failed", page.StandardOutput);
    }
}
