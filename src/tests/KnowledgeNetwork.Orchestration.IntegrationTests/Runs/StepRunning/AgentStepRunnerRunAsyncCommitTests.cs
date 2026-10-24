using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncCommitTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_StepSucceeds_PushesBranch()
    {
        using var repository = await TempOriginRepository.NewAsync(RunBranch);

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits).Build();

        var run = RunBuilder.Usual().InDirectory(repository.Directory).OnBranch(repository.Branch).Build();
        var result = await runner.RunAsync(run, 1, Brief);

        result.Succeeded.ShouldBeTrue();
        (await repository.OriginHasBranchAsync(repository.Branch)).ShouldBeTrue("the branch never reached the remote");
    }

    [NeedsGitFact]
    public async Task RunAsync_StepFails_PushesBranch()
    {
        using var repository = await TempOriginRepository.NewAsync(RunBranch);

        var agent = ScriptedAgent.Saying("I have made all the required changes.");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits).Build();

        var run = RunBuilder.Usual().InDirectory(repository.Directory).OnBranch(repository.Branch).Build();
        var result = await runner.RunAsync(run, 2, Brief);

        result.Succeeded.ShouldBeFalse();
        (await repository.OriginHasBranchAsync(repository.Branch)).ShouldBeTrue("a failed step's commit never reached the remote");
    }

    [NeedsGitFact]
    public async Task RunAsync_PushFails_SucceedsAndLogsWarning()
    {
        // The working copy here has no remote at all, the way it would if the network were the
        // one thing not to cooperate. Either way the step's own result must not change.
        using var repository = await TempRepository.NewAsync();
        var pushLog = new RecordingLogger<StepCommits>();
        var commits = new StepCommits(repository.Git, Options.Create(new WorkspaceOptions()), pushLog);

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), commits).Build();

        var result = await runner.RunAsync(
            RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(),
            1,
            Brief);

        result.Succeeded.ShouldBeTrue();
        result.Detail.ShouldContain("plan", Case.Insensitive);
        pushLog.Entries.ShouldContain(entry => entry.Level == LogLevel.Warning);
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

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(),
                1,
                Brief,
                cancel.Token);

        result.Succeeded.ShouldBeTrue();
        result.Commit.ShouldBe(await repository.Commits.HeadAsync(repository.Path));
        (await repository.TrailersOfHeadAsync())["Outcome"].ShouldBe("succeeded");
    }

    [NeedsGitFact]
    public async Task RunAsync_TwoCheckSteps_CommitsEachPosition()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Checking(AgentStepRunnerBuilder.Buttons, "PASS", "dotnet test");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits).Build();

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Check(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        (await runner.RunAsync(run, 2, Brief)).Succeeded.ShouldBeTrue();
        var first = await repository.TrailersOfHeadAsync();

        (await runner.RunAsync(run, 3, Brief)).Succeeded.ShouldBeTrue();
        var second = await repository.TrailersOfHeadAsync();

        first["Step"].ShouldBe("check");
        first["Step-Id"].ShouldBe("3");
        first["Step-Position"].ShouldBe("2");
        second["Step"].ShouldBe("check");
        second["Step-Id"].ShouldBe("4");
        second["Step-Position"].ShouldBe("3");
    }

    [NeedsGitFact]
    public async Task RunAsync_StepSucceeds_RecordCarriesNoSentence()
    {
        // A succeeded step's sentence is produced by the very commit that carries the record, so the
        // record inside that commit still has no sentence: the next step's rebuild fills it in.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying("1. Read the card."), RunStepKind.Plan);

        result.Succeeded.ShouldBeTrue();
        result.Detail.ShouldContain("Read the card and wrote a plan", Case.Sensitive);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldNotContain("Read the card and wrote a plan", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckGoesRound_RecordCarriesNoSentence()
    {
        // A Check the loop sends round has not ended the run, so its sentence is the next rebuild's
        // to write, not a failure's.
        using var repository = await TempRepository.NewAsync();

        await Run(
            repository,
            ScriptedAgent.Checking(
                AgentStepRunnerBuilder.Buttons, "FAIL", "FAIL\nReaderTests fails.", failures: ["ReaderTests fails."]),
            RunStepKind.Check);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldNotContain("ReaderTests fails", Case.Sensitive);
        page.StandardOutput.ShouldNotContain("The check step failed", Case.Sensitive);
    }
}
