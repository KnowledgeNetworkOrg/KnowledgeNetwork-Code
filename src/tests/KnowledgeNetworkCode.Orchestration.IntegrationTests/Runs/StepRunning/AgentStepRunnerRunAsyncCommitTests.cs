using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncCommitTests : AgentStepRunnerTestsBase
{
    [NeedsGitFactTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunAsync_AStepEnds_PushesTheBranch(bool succeeds)
    {
        // Whether the step succeeded or failed, the branch on GitHub is never more than one step
        // behind the working copy.
        using var repository = await PreparedOriginRepository.NewAsync(
            PreparedOriginRepository.Shape.BaseOnTheRunBranch);

        var agent = succeeds
            ? ScriptedAgent.Saying("1. Read the card.\nAssumptions: none")
            : ScriptedAgent.Saying("I have made all the required changes.");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits).Build();

        var run = RunBuilder.Usual().InDirectory(repository.Directory).OnBranch(repository.Branch).Build();
        var result = await runner.RunAsync(run, succeeds ? 1 : 2, Brief);

        result.Succeeded.ShouldBe(succeeds);
        (await repository.OriginHasBranchAsync(repository.Branch)).ShouldBeTrue(
            succeeds ? "the branch never reached the remote" : "a failed step's commit never reached the remote");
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

    [Fact]
    public async Task RunAsync_TwoCheckSteps_CommitsEachPosition()
    {
        // The trailers the runner hands the store in each step's commit request; git's own trailer
        // parsing is proven in StepSealTests.
        using var repository = new SeededRepository();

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
        var first = repository.Commits.Written[^1];

        (await runner.RunAsync(run, 3, Brief)).Succeeded.ShouldBeTrue();
        var second = repository.Commits.Written[^1];

        Trailer(first, "Step").ShouldBe("check");
        Trailer(first, "Step-Id").ShouldBe("3");
        Trailer(first, "Step-Position").ShouldBe("2");
        Trailer(second, "Step").ShouldBe("check");
        Trailer(second, "Step-Id").ShouldBe("4");
        Trailer(second, "Step-Position").ShouldBe("3");
    }

    private static string Trailer(InMemoryStepCommits.WrittenStepCommit written, string key) =>
        written.Request.Trailers.Single(pair => pair.Key == key).Value;

    [NeedsGitFact]
    public async Task RunAsync_APlanThatDoesNotEndTheRun_RecordCarriesNoSentence()
    {
        // A succeeded step's sentence is produced by the very commit that carries the record, which
        // is the step's own here, so the record inside it has no sentence yet.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying("1. Read the card."), RunStepKind.Plan);

        result.Succeeded.ShouldBeTrue();
        result.Detail.ShouldContain("Read the card and wrote a plan", Case.Sensitive);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldNotContain("Read the card and wrote a plan", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ACheckThatGoesRound_RecordCarriesNoSentence()
    {
        // A Check the loop sends round has not ended the run, so the record inside its commit has no
        // sentence either, and the next rebuild fills it in.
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
