using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncResolveTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_Resolve_HandsTheAgentTheConflictedFiles()
    {
        // The base branch moved and merging it in conflicts, so the agent is handed the files that
        // conflict and told to resolve every one of them.
        using var repository = await ConflictingAsync("ours\n", "theirs\n");

        var agent = ScriptedAgent.Editing("README.md", "both\n", "Resolved.");

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithBaseMerge(new BaseMerge(
                    repository.Git, Options.Create(new WorkspaceOptions()), NullLogger<BaseMerge>.Instance))
            .Build()
            .RunAsync(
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

        result.Succeeded.ShouldBeTrue();

        var prompt = agent.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("README.md", Case.Sensitive);
        prompt.ShouldContain("resolve every conflict", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ResolveRemovesEveryMarker_CommitsAMerge()
    {
        // The agent removed the markers, so the step's own commit concludes the merge: it has two
        // parents, and the resolved file is on the branch.
        using var repository = await ConflictingAsync("ours\n", "theirs\n");

        var agent = ScriptedAgent.Editing("README.md", "both\n", "Resolved.");

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithBaseMerge(new BaseMerge(
                    repository.Git, Options.Create(new WorkspaceOptions()), NullLogger<BaseMerge>.Instance))
            .Build()
            .RunAsync(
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

        result.Succeeded.ShouldBeTrue();
        result.Commit.ShouldNotBeNull();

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

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithBaseMerge(new BaseMerge(
                    repository.Git, Options.Create(new WorkspaceOptions()), NullLogger<BaseMerge>.Instance))
            .Build()
            .RunAsync(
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

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithBaseMerge(new BaseMerge(
                    repository.Git, Options.Create(new WorkspaceOptions()), NullLogger<BaseMerge>.Instance))
            .Build()
            .RunAsync(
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

        result.Succeeded.ShouldBeTrue();
        result.Detail.ShouldContain("merged without a conflict this time", Case.Sensitive);
        agent.Prompts.ShouldBeEmpty();
        result.Commit.ShouldNotBeNull();
    }

    [NeedsGitFact]
    public async Task RunAsync_LandFixAfterACheck_RunsAsAFixWithoutOpeningTheBaseMerge()
    {
        // A Land-loop Fix answers a Check, not a merge: with no base merge available it still runs,
        // and it is handed the Check's failures with the Fix-after-Check prompt.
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

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);
        fixer.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.FixAfterCheck(
            Brief,
            "FAIL\nReaderTests fails.",
            findings: FindingsLedger.ForStep(checkedRun, 5)));
    }

    [NeedsGitFact]
    public async Task RunAsync_LandFixAfterACheckChangesNothingAndAnswersNotFixed_Succeeds()
    {
        // The Land loop's Fix answers a Check like any other Fix after a Check: it may leave a
        // failure it cannot fix open, with why, and the step still succeeds.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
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
            })
            .WithStep(6, step => step with { Origin = RunStepOrigin.LandLoop, Stage = RunStage.Delivery });

        var failure = FindingsLedger.ForStep(checkedRun, 5).MustAnswer.ShouldHaveSingleItem().Id;

        var fixer = ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [(AnswerFindingButton.Name, new
            {
                id = failure,
                answer = "NOT_FIXED",
                because = "ReaderTests is flaky and outside this card.",
            })],
            "I changed nothing; the test is flaky.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);
        result.Detail.ShouldContain("Changed nothing in", Case.Sensitive);
        result.Findings!.Answers.ShouldHaveSingleItem().Answer.ShouldBe(FindingAnswerKind.NotFixed);
    }

    private static async Task<TempOriginRepository> ConflictingAsync(string ours, string theirs)
    {
        var repository = await TempOriginRepository.NewAsync(RunBranch);

        await repository.CommitAsync("Change #31", "README.md", ours);
        await repository.AdvanceBaseAsync("README.md", theirs);

        return repository;
    }
}
