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
    public async Task RunAsync_PlanStepFinishes_CommitsRunRecord()
    {
        // The plan step is the hard case: it is told to commit no files at all, and still has to
        // carry the run's record forward, because otherwise the branch on GitHub would be readable
        // only from the step that happened to edit something.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");

        Assert.True((await Run(repository, agent, RunStepKind.Plan)).Succeeded);

        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        Assert.Contains(".kncode/runs/a3f21b9c.md", committed.StandardOutput);

        // And the version in that commit shows the step it is committing already marked with how
        // it ended, rather than still running.
        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains("### 2. plan — agent — succeeded", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStepFinishes_WritesItsWordsToAFileInItsCommit()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var result = await Run(repository, agent, RunStepKind.Plan);

        Assert.True(result.Succeeded);

        var path = ".kncode/runs/a3f21b9c/002-plan-claude.md";

        Assert.Contains(
            "1. Read the card.",
            await repository.Commits.FileAsync(repository.Path, result.Commit!, path));

        // The words are in the file now, not the message: what was the body is sealed beside it,
        // and the message keeps the subject and the trailers it is read by.
        Assert.DoesNotContain("Read the card", await repository.MessageOfHeadAsync());
        Assert.Equal("plan", (await repository.TrailersOfHeadAsync())["Step"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStep_CommitsPlanWithNoFiles()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\n2. Change the reader.\nAssumptions: none");
        var result = await Run(repository, agent, RunStepKind.Plan);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Commit);
        Assert.Equal(2, await repository.CommitCountAsync());
        Assert.Contains("plan", result.Detail, StringComparison.OrdinalIgnoreCase);

        // What the next step is handed: the file this commit sealed, not the message.
        Assert.Contains(
            "Change the reader",
            await repository.Commits.FileAsync(
                repository.Path, result.Commit!, ".kncode/runs/a3f21b9c/002-plan-claude.md"));

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.Equal("plan", trailers["Step"]);
        Assert.Equal("2", trailers["Step-Id"]);
        Assert.Equal("1", trailers["Step-Position"]);
        Assert.Equal("someone/some-repo#31", trailers["Card"]);
        Assert.Equal("succeeded", trailers["Outcome"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStepWritesFiles_LeavesThemUncommitted()
    {
        // It was told to read and not to edit. Sweeping up what it wrote anyway would hide the
        // fact that it disobeyed, and attribute the files to a step that never claimed them.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Editing("sneaky.cs", "// not asked for\n", "A plan.");
        var result = await Run(repository, agent, RunStepKind.Plan);

        Assert.True(result.Succeeded);
        Assert.True(await repository.Commits.AnythingChangedAsync(repository.Path));
    }

    [NeedsGitFact]
    public async Task RunAsync_EditStep_SendsThePlanStepsFile()
    {
        // The plan an edit step is handed is the nearest earlier agent step's file, read out of
        // that step's commit rather than carried in memory, so a run restarted between the two
        // still has it.
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(
            run.Succeeded(1, planned.Detail).Recording(1, planned.Commit, planned.SessionId), 2, Brief);

        Assert.True(edited.Succeeded);

        var prompt = Assert.Single(editor.Prompts);

        Assert.Contains("1. Buffer the reads.", prompt);
        Assert.Contains("Do not run git", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStepRenamed_SendsPlanPrompt()
    {
        // The kind decides; the name is only a label a person may have changed.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("1. Read the card.\nAssumptions: none");
        var runner = new AgentStepRunner(new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Think it over", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]),
        };

        var result = await runner.RunAsync(run, 1, Brief);

        Assert.True(result.Succeeded);
        Assert.Equal(AgentPrompts.Plan(Brief), Assert.Single(agent.Prompts));
        Assert.Equal("think it over", (await repository.TrailersOfHeadAsync())["Step"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanCommitCannotBeWritten_StillSucceeds()
    {
        // Only a Review's or a Check's words are answered by a later step, so a Plan whose commit
        // could not be written still counts.
        using var repository = await TempRepository.NewAsync();

        var planner = ScriptedAgent.Saying("1. Read the card.");
        var result = await Runner(repository, planner, new CommitsThatCannotWrite(repository.Commits))
            .RunAsync(NewRun(repository.Path), 1, Brief);

        Assert.True(result.Succeeded);
        Assert.Null(result.Commit);
        Assert.DoesNotContain("no later step could read them", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterPlan_SendsTheOrdinaryPrompt()
    {
        // An Edit that is not answering a review is handed the plan, exactly as before. The fix
        // prompt is chosen by what ran before, and nothing else changes for an ordinary change.
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        Assert.True(edited.Succeeded);
        Assert.Equal(
            AgentPrompts.Edit(Brief, "1. Buffer the reads.\nAssumptions: none"),
            Assert.Single(editor.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_PlanStepRanWithAModel_ItsWordsAreStillFound()
    {
        // A step's file name carries the model it ran with, so a reader handed a run without that
        // fact computes a different name and finds nothing. The helper records what the coordinator
        // records, which is what makes the hand-over real rather than a lucky fallback.
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path).WithStep(1, step => step with { Model = "claude-sonnet-5" });

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);
        Assert.Equal("claude-sonnet-5", planned.RanWith?.Model);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        Assert.True(edited.Succeeded);
        Assert.Contains("1. Buffer the reads.", Assert.Single(editor.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_StepInsertedInFrontOfThePlan_StillSendsThePlansFile()
    {
        // The plan's file is sealed while the plan stands at position 1; two steps are then put in
        // front of it, so the edit finds the plan at position 3 while its identity stays 2. Finding
        // the words is what makes the hand-over name the file by the plan's identity, not by its new
        // position or by that position plus one (#374).
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        var grown = run.InsertingAfter(
            0,
            RunStage.Plan,
            [
                new RunStep
                {
                    Name = "In front",
                    Kind = RunStepKind.Edit,
                    Performer = RunPerformer.Agent,
                },
                new RunStep
                {
                    Name = "Also in front",
                    Kind = RunStepKind.Edit,
                    Performer = RunPerformer.Agent,
                },
            ]);

        // The plan is at position 3 now, and the edit it is handed to sits at position 4.
        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(grown, (3, planned)), 4, Brief);

        Assert.True(edited.Succeeded);
        Assert.Contains("1. Buffer the reads.", Assert.Single(editor.Prompts));
    }
}
