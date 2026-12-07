using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncPlanTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_PlanStepFinishes_CommitsTheRecordAndItsWordsFileOnly()
    {
        // The plan is told to commit no files at all, and still carries the run's record forward,
        // because otherwise the branch on GitHub would be readable only from the step that happened
        // to edit something. What it wrote anyway stays out of the commit.
        using var repository = await TemplateRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\n2. Change the reader.\nAssumptions: none");
        var result = await Run(repository, agent, RunStepKind.Plan);

        result.Succeeded.ShouldBeTrue();
        result.Commit.ShouldNotBeNull();
        result.Detail.ShouldContain("plan", Case.Insensitive);
        (await repository.CommitCountAsync()).ShouldBe(2);

        var wordsFile = ".kncode/runs/a3f21b9c/002-plan-claude.md";

        (await repository.Commits.FileAsync(repository.Path, result.Commit!, wordsFile))
            .ShouldContain("Change the reader", Case.Sensitive);

        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        var paths = committed.StandardOutput.Split(
            '\n',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        paths.ShouldContain(".kncode/runs/a3f21b9c.md");
        paths.ShouldContain(wordsFile);
        paths.Length.ShouldBe(2);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldContain("### 2. plan \u2014 agent \u2014 succeeded", Case.Sensitive);

        // The words are in the file now, not the message: the message keeps the subject and the
        // trailers it is read by.
        (await repository.MessageOfHeadAsync()).ShouldNotContain("Read the card", Case.Sensitive);

        var trailers = await repository.TrailersOfHeadAsync();

        trailers["Step"].ShouldBe("plan");
        trailers["Step-Id"].ShouldBe("2");
        trailers["Step-Position"].ShouldBe("1");
        trailers["Card"].ShouldBe("someone/some-repo#31");
        trailers["Outcome"].ShouldBe("succeeded");
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStepWritesFiles_LeavesThemUncommitted()
    {
        // It was told to read and not to edit. Sweeping up what it wrote anyway would hide the
        // fact that it disobeyed, and attribute the files to a step that never claimed them.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Editing("sneaky.cs", "// not asked for\n", "A plan.");
        var result = await Run(repository, agent, RunStepKind.Plan);

        result.Succeeded.ShouldBeTrue();
        (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeTrue();
    }

    [Fact]
    public async Task RunAsync_EditStep_SendsThePlanStepsFile()
    {
        // The plan an edit step is handed is the nearest earlier agent step's file, read out of
        // that step's commit rather than carried in memory, so a run restarted between the two
        // still has it.
        using var repository = new SeededRepository();
        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        planned.Succeeded.ShouldBeTrue();

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(run.Succeeded(1, planned.Detail).Recording(1, planned.Commit, planned.SessionId), 2, Brief);

        edited.Succeeded.ShouldBeTrue();

        var prompt = editor.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("1. Buffer the reads.", Case.Sensitive);
        prompt.ShouldContain("Do not run git", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStepRenamed_CommitsUnderItsOwnName()
    {
        // The kind picks the prompt (a unit row); the name is the label a person gave the step, and
        // that label is what its commit's Step trailer carries.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits).Build();

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan().Named("Think it over"),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var result = await runner.RunAsync(run, 1, Brief);

        result.Succeeded.ShouldBeTrue();
        (await repository.TrailersOfHeadAsync())["Step"].ShouldBe("think it over");
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanCommitCannotBeWritten_StillSucceeds()
    {
        // Only a Review's or a Check's words are answered by a later step, so a Plan whose commit
        // could not be written still counts.
        using var repository = await TempRepository.NewAsync();

        var planner = ScriptedAgent.Saying("1. Read the card.");
        var result = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(planner),
                new CommitsThatCannotWrite(repository.Commits))
            .Build()
            .RunAsync(RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(), 1, Brief);

        result.Succeeded.ShouldBeTrue();
        result.Commit.ShouldBeNull();
        result.Detail.ShouldNotContain("no later step could read them", Case.Sensitive);
    }
}
