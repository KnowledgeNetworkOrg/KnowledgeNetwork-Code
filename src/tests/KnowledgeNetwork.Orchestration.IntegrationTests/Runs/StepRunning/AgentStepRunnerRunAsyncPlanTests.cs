using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncPlanTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_PlanStepFinishes_CommitsRunRecord()
    {
        // The plan step is the hard case: it is told to commit no files at all, and still has to
        // carry the run's record forward, because otherwise the branch on GitHub would be readable
        // only from the step that happened to edit something.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");

        (await Run(repository, agent, RunStepKind.Plan)).Succeeded.ShouldBeTrue();

        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        committed.StandardOutput.ShouldContain(".kncode/runs/a3f21b9c.md", Case.Sensitive);

        // And the version in that commit shows the step it is committing already marked with how
        // it ended, rather than still running.
        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldContain("### 2. plan — agent — succeeded", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStepFinishes_WritesItsWordsToAFileInItsCommit()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var result = await Run(repository, agent, RunStepKind.Plan);

        result.Succeeded.ShouldBeTrue();

        var path = ".kncode/runs/a3f21b9c/002-plan-claude.md";

        (await repository.Commits.FileAsync(repository.Path, result.Commit!, path)).ShouldContain("1. Read the card.", Case.Sensitive);

        // The words are in the file now, not the message: what was the body is sealed beside it,
        // and the message keeps the subject and the trailers it is read by.
        (await repository.MessageOfHeadAsync()).ShouldNotContain("Read the card", Case.Sensitive);
        (await repository.TrailersOfHeadAsync())["Step"].ShouldBe("plan");
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStep_CommitsPlanWithNoFiles()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\n2. Change the reader.\nAssumptions: none");
        var result = await Run(repository, agent, RunStepKind.Plan);

        result.Succeeded.ShouldBeTrue();
        result.Commit.ShouldNotBeNull();
        (await repository.CommitCountAsync()).ShouldBe(2);
        result.Detail.ShouldContain("plan", Case.Insensitive);

        // What the next step is handed: the file this commit sealed, not the message.
        (await repository.Commits.FileAsync(
                repository.Path, result.Commit!, ".kncode/runs/a3f21b9c/002-plan-claude.md")).ShouldContain("Change the reader", Case.Sensitive);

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

    [NeedsGitFact]
    public async Task RunAsync_EditStep_SendsThePlanStepsFile()
    {
        // The plan an edit step is handed is the nearest earlier agent step's file, read out of
        // that step's commit rather than carried in memory, so a run restarted between the two
        // still has it.
        using var repository = await TempRepository.NewAsync();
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
    public async Task RunAsync_PlanStepRenamed_SendsPlanPrompt()
    {
        // The kind decides; the name is only a label a person may have changed.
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
        agent.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.Plan(Brief));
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

    [NeedsGitFact]
    public async Task RunAsync_EditAfterPlan_SendsTheOrdinaryPrompt()
    {
        // An Edit that is not answering a review is handed the plan, exactly as before. The fix
        // prompt is chosen by what ran before, and nothing else changes for an ordinary change.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        planned.Succeeded.ShouldBeTrue();

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 2, Brief);

        edited.Succeeded.ShouldBeTrue();
        editor.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.Edit(Brief, "1. Buffer the reads.\nAssumptions: none"));
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStepRanWithAModel_ItsWordsAreStillFound()
    {
        // A step's file name carries the model it ran with, so a reader handed a run without that
        // fact computes a different name and finds nothing. The helper records what the coordinator
        // records, which is what makes the hand-over real rather than a lucky fallback.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.Usual()
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build()
            .WithStep(1, step => step with { Model = "claude-sonnet-5" });

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        planned.Succeeded.ShouldBeTrue();
        (planned.RanWith?.Model).ShouldBe("claude-sonnet-5");

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 2, Brief);

        edited.Succeeded.ShouldBeTrue();
        editor.Prompts.ShouldHaveSingleItem().ShouldContain("1. Buffer the reads.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_StepInsertedInFrontOfThePlan_StillSendsThePlansFile()
    {
        // The plan's file is sealed while the plan stands at position 1; two steps are then put in
        // front of it, so the edit finds the plan at position 3 while its identity stays 2. Finding
        // the words is what makes the hand-over name the file by the plan's identity, not by its new
        // position or by that position plus one (#374).
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        planned.Succeeded.ShouldBeTrue();

        var grown = run.InsertingAfter(
            0,
            RunStage.Plan,
            [
                StepBuilder.Edit().Named("In front").Build(),
                StepBuilder.Edit().Named("Also in front").Build(),
            ]);

        // The plan is at position 3 now, and the edit it is handed to sits at position 4.
        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(After(grown, (3, planned)), 4, Brief);

        edited.Succeeded.ShouldBeTrue();
        editor.Prompts.ShouldHaveSingleItem().ShouldContain("1. Buffer the reads.", Case.Sensitive);
    }
}
