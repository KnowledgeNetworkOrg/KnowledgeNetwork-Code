using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncResolveTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_Resolve_HandsTheAgentTheConflictedFiles()
    {
        // The base branch moved and merging it in conflicts, so the agent is handed the files that
        // conflict; the agent resolves them, and its own commit concludes the merge.
        using var repository = await ConflictingAsync("ours\n", "theirs\n");

        var agent = ScriptedAgent.Editing("README.md", "both\n", "Resolved.");
        var result = await ResolveAsync(repository, agent);

        result.Succeeded.ShouldBeTrue(result.Detail);
        result.Commit.ShouldNotBeNull();

        // The wording is a prompt row of its own; what only a real merge can show is that the list
        // the merge found reaches the prompt.
        agent.Prompts.ShouldHaveSingleItem().ShouldContain("README.md", Case.Sensitive);

        var text = await File.ReadAllTextAsync(Path.Combine(repository.Directory, "README.md"));

        text.Replace("\r\n", "\n").ShouldBe("both\n");

        var parents = await repository.Git.RunAsync(
            repository.Directory, ["rev-list", "--parents", "-n", "1", "HEAD"]);

        parents.StandardOutput.Trim().Split(' ').Length.ShouldBe(3);
    }

    [NeedsGitFact]
    public async Task RunAsync_ResolveLeavesAMarker_FailsAndUndoesTheMerge()
    {
        // A marker left behind fails the step as an Edit that changed nothing does, and its merge is
        // undone, so no half-resolved merge is ever committed. Retry runs the Resolve again.
        using var repository = await ConflictingAsync("ours\n", "theirs\n");

        var agent = ScriptedAgent.Editing(
            "README.md", "<<<<<<< HEAD\nours\n=======\ntheirs\n>>>>>>> origin/main\n", "Left it in.");

        var result = await ResolveAsync(repository, agent);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("conflict markers", Case.Sensitive);

        var merge = await repository.Git.TryRunAsync(
            repository.Directory, ["rev-parse", "-q", "--verify", "MERGE_HEAD"]);

        merge.Succeeded.ShouldBeFalse("a merge was left open");

        var parents = await repository.Git.RunAsync(
            repository.Directory, ["rev-list", "--parents", "-n", "1", "HEAD"]);

        parents.StandardOutput.Trim().Split(' ').Length.ShouldBe(2);
    }

    [NeedsGitFact]
    public async Task RunAsync_ResolveBaseNowMergesCleanly_CommitsWithoutTheAgent()
    {
        // The base moved but no longer conflicts, so no agent is launched: the merge is committed as
        // it stands and says so.
        using var repository = await TempOriginRepository.NewAsync(RunBranch);

        await repository.CommitAsync("Change #31", "ours.txt", "ours\n");
        await repository.AdvanceBaseAsync("theirs.txt", "theirs\n");

        var agent = ScriptedAgent.Saying("This agent must not run.");
        var result = await ResolveAsync(repository, agent);

        result.Succeeded.ShouldBeTrue();
        result.Detail.ShouldContain("merged without a conflict this time", Case.Sensitive);
        agent.Prompts.ShouldBeEmpty();
        result.Commit.ShouldNotBeNull();
    }

    [NeedsGitFact]
    public async Task RunAsync_LandFixAfterACheck_RunsAsAFixWithoutOpeningTheBaseMerge()
    {
        // A Land-loop Fix answers a Check, not a merge: the pretend merge is never started, and it
        // is handed the Check's failures with the Fix-after-Check prompt.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var checkedRun = (await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails."))
            .WithStep(5, step => step with
            {
                Origin = RunStepOrigin.LandLoop,
                Stage = RunStage.Delivery,
                ForACheck = true,
            });

        var merge = new PretendBaseMerge();
        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .WithBaseMerge(merge)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);
        fixer.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.FixAfterCheck(
            Brief,
            "FAIL\nReaderTests fails.",
            findings: FindingsLedger.ForStep(checkedRun, 5)));
        merge.Starts.ShouldBe(0);
    }

    [NeedsGitFact]
    public async Task RunAsync_ResolveAgentFails_ClosesTheMergeBeforeItsCommit()
    {
        // A Resolve whose agent failed must not leave its merge open for the failed step's commit to
        // sweep in as a merge of its own.
        using var repository = await ConflictingAsync("ours\n", "theirs\n");

        var agent = ScriptedAgent.Editing("README.md", "both\n", "Could not finish.", AgentOutcome.Failed);
        var result = await ResolveAsync(repository, agent);

        result.Succeeded.ShouldBeFalse();
        result.Commit.ShouldNotBeNull();

        var merge = await repository.Git.TryRunAsync(
            repository.Directory, ["rev-parse", "-q", "--verify", "MERGE_HEAD"]);

        merge.Succeeded.ShouldBeFalse("a merge was left open");

        var parents = await repository.Git.RunAsync(
            repository.Directory, ["rev-list", "--parents", "-n", "1", "HEAD"]);

        parents.StandardOutput.Trim().Split(' ').Length.ShouldBe(2);
    }

    [NeedsGitFact]
    public async Task RunAsync_ResolveWhoseCommitCannotBeWritten_FailsAndClosesTheMerge()
    {
        // A Resolve whose own commit git refuses must not leave its merge open for the next step's
        // commit to conclude.
        using var repository = await ConflictingAsync("ours\n", "theirs\n");

        var agent = ScriptedAgent.Editing("README.md", "both\n", "Resolved.");
        var result = await ResolveAsync(repository, agent, new CommitsThatCannotWrite(repository.Commits));

        result.Succeeded.ShouldBeFalse();
        result.Commit.ShouldBeNull();
        result.Detail.ShouldContain("its merge was closed", Case.Sensitive);

        var merge = await repository.Git.TryRunAsync(
            repository.Directory, ["rev-parse", "-q", "--verify", "MERGE_HEAD"]);

        merge.Succeeded.ShouldBeFalse("a merge was left open");
    }

    [NeedsGitFact]
    public async Task RunAsync_ResolveBaseNowMergesCleanlyButCannotCommit_FailsAndClosesTheMerge()
    {
        // A clean merge whose commit git refuses must say so and close the merge, rather than hand a
        // failed commit to the next step.
        using var repository = await TempOriginRepository.NewAsync(RunBranch);

        await repository.CommitAsync("Change #31", "ours.txt", "ours\n");
        await repository.AdvanceBaseAsync("theirs.txt", "theirs\n");

        var agent = ScriptedAgent.Saying("This agent must not run.");
        var result = await ResolveAsync(repository, agent, new CommitsThatCannotWrite(repository.Commits));

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("could not be committed, so it was closed", Case.Sensitive);
        agent.Prompts.ShouldBeEmpty();

        var merge = await repository.Git.TryRunAsync(
            repository.Directory, ["rev-parse", "-q", "--verify", "MERGE_HEAD"]);

        merge.Succeeded.ShouldBeFalse("a merge was left open");
    }

    [NeedsGitFact]
    public async Task RunAsync_ResolveAgentThrows_ClosesTheMergeAndRethrows()
    {
        using var repository = await TempRepository.NewAsync();
        var merge = new PretendBaseMerge { StartConflicts = ["README.md"] };

        var agent = new ScriptedAgent(_ => throw new InvalidOperationException("boom"));
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithBaseMerge(merge)
            .Build();

        await Should.ThrowAsync<InvalidOperationException>(
            () => runner.RunAsync(ResolveRun(repository), 1, Brief));

        merge.Closes.ShouldBe(1);
    }

    [NeedsGitFact]
    public async Task RunAsync_ResolveRunsOutOfTimeAfterTheAgent_ClosesTheMerge()
    {
        using var repository = await TempRepository.NewAsync();
        var merge = new PretendBaseMerge { StartConflicts = ["README.md"] };
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new FakeTimeProvider();

        var agent = ScriptedAgent.Editing("README.md", "both\n", "Resolved.");
        var runner = new AgentStepRunnerBuilder(
                new TestAgentRegistry(agent),
                new HoldingCommits(repository.Commits, holding))
            .WithBaseMerge(merge)
            .WithTime(clock)
            .Build();

        var running = runner.RunAsync(ResolveRun(repository), 1, Brief);

        await holding.Task.WaitAsync(TestWaits.StuckAfter);
        clock.Advance(TimeSpan.FromMinutes(30));

        var result = await running.WaitAsync(TestWaits.StuckAfter);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("ran out of time", Case.Sensitive);
        merge.Closes.ShouldBeGreaterThan(0);
    }

    [NeedsGitFact]
    public async Task RunAsync_ResolveAfterAReviewWritesAFlagLine_RaisesNoFlag()
    {
        // A Resolve directly after a Review is still a Resolve, not a Fix: its reply is never read
        // for a flag, because its prompt never asks for one.
        using var repository = await TempRepository.NewAsync();
        var merge = new PretendBaseMerge { StartConflicts = ["README.md"] };

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main")
            .Build();

        var agent = ScriptedAgent.Editing(
            "README.md", "both\n", "Resolved.\n\nFLAG: scope: Should the other branch's rename stay?");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithBaseMerge(merge)
            .Build()
            .RunAsync(run, 4, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);
        result.Flag.ShouldBeNull();
    }

    private static Run ResolveRun(TempRepository repository) =>
        RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main")
            .Build();

    private static Task<AgentStepResult> ResolveAsync(
        TempOriginRepository repository,
        IAgentHarness agent,
        IStepCommits? commits = null)
    {
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), commits ?? repository.Commits)
            .WithBaseMerge(new BaseMerge(
                repository.Git, Options.Create(new WorkspaceOptions()), NullLogger<BaseMerge>.Instance))
            .Build();

        return runner.RunAsync(
            RunBuilder.WithSteps(
                    StepBuilder.Prepare(),
                    StepBuilder.Edit().InsertedBy(RunStepOrigin.LandLoop, 1),
                    StepBuilder.Land())
                .InDirectory(repository.Directory)
                .OnBranch(repository.Branch)
                .CutFrom("main", repository.BaseCommit)
                .Build(),
            1,
            Brief);
    }

    private static async Task<TempOriginRepository> ConflictingAsync(string ours, string theirs)
    {
        var repository = await TempOriginRepository.NewAsync(RunBranch);

        await repository.CommitAsync("Change #31", "README.md", ours);
        await repository.AdvanceBaseAsync("README.md", theirs);

        return repository;
    }
}
