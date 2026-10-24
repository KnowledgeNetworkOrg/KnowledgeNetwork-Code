using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncEditTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_AgentSaysNothing_WritesThePlaceholderToItsFile()
    {
        // An empty reply is still words about the step. Leaving the file out would make "said
        // nothing" indistinguishable from "never ran".
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying(""), RunStepKind.Plan);

        var file = await repository.Commits.FileAsync(
            repository.Path, result.Commit!, ".kncode/runs/a3f21b9c/002-plan-claude.md");

        file.ShouldBe("The agent said nothing.");
    }

    [NeedsGitFact]
    public async Task RunAsync_WordsFileCannotBeWritten_SaysSoAndStillSucceeds()
    {
        // The file is the handover now, so failing to write it is part of what happened rather than
        // only a log line: the step's own sentence is where a person looks mid-run. A directory
        // standing where the file goes is the portable way to make the write fail.
        using var repository = await TempRepository.NewAsync();

        Directory.CreateDirectory(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c", "002-plan-claude.md"));

        var result = await Run(repository, ScriptedAgent.Saying("1. Read the card."), RunStepKind.Plan);

        result.Succeeded.ShouldBeTrue();
        result.Commit.ShouldNotBeNull();
        result.Detail.ShouldContain("Its words could not be written to its file.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgentAnnouncesModelAndEffort_NamesItsFileByThem()
    {
        // The path a later step computes has to match the one the writer used, and the model and
        // effort are the parts of what an agent ran with that tell two runs apart.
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

        (await repository.Commits.FileAsync(
                repository.Path, result.Commit!, ".kncode/runs/a3f21b9c/002-plan-claude-sonnet-5-xhigh.md")).ShouldContain("1. Read the card.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditOnlyTouchesRecord_FailsAsNoChange()
    {
        // The agent works in the same folder as the record and can edit or delete it. Nothing under
        // the tool's own bookkeeping folder may ever count as work the run did — otherwise this run
        // would be judged a successful change and would go on to open a pull request with no
        // change in it.
        using var repository = await TempRepository.NewAsync();

        // A first step, so the record is on the branch and the damage below is a real modification
        // rather than an untracked file.
        (await Run(repository, ScriptedAgent.Saying("1. Read the card."), RunStepKind.Plan)).Succeeded.ShouldBeTrue();

        var meddling = ScriptedAgent.Editing(
            ".kncode/runs/a3f21b9c.md",
            "the agent scribbled over the record\n",
            "I have made all the required changes.");

        var result = await Run(repository, meddling, RunStepKind.Edit);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("changed no files", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditChangesNoFiles_Fails()
    {
        // The one guard that cannot be taken from the agent's own account of itself. An agent
        // reporting success having touched nothing is the most likely quiet failure there is.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("I have made all the required changes.");
        var result = await Run(repository, agent, RunStepKind.Edit);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("changed no files", Case.Sensitive);

        // Still committed, so the failure can be looked at rather than guessed at.
        (await repository.CommitCountAsync()).ShouldBe(2);
        (await repository.TrailersOfHeadAsync())["Outcome"].ShouldBe("failed");
    }

    [NeedsGitFact]
    public async Task RunAsync_EditChangesFiles_ReportsSize()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\nthree\n", "Added a reader.");
        var result = await Run(repository, agent, RunStepKind.Edit);

        result.Succeeded.ShouldBeTrue();

        // Shape and size, which is the fastest honest signal about whether a card was too big.
        result.Detail.ShouldContain("1 file", Case.Sensitive);
        result.Detail.ShouldContain("3 lines added", Case.Sensitive);

        (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task RunAsync_PreviousStepHasNoCommit_SendsNoneOfAnOlderStepsWords()
    {
        // A step whose commit could not be written still ran and still reported success, so the
        // next step must not be handed an older step's words as though they were what just
        // happened. The in-memory handover this replaced always carried the immediately previous
        // step's own words; walking further back would be a regression it never had.
        using var repository = await TempRepository.NewAsync();

        // An ordinary Edit straight after the edit, because a Review and a Check are both handed
        // the plan by design.
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        planned.Succeeded.ShouldBeTrue();

        // The edit step ran and succeeded, but no commit was recorded for it.
        var afterEdit = run
            .Succeeded(1, planned.Detail)
            .Recording(1, planned.Commit, planned.SessionId)
            .Succeeded(2, "Changed 1 file, 1 line added and 0 removed in 4s.");

        var editor = ScriptedAgent.Editing("src/Other.cs", "one\n", "Done.");
        var editedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(afterEdit, 3, Brief);

        editedResult.Succeeded.ShouldBeTrue();

        var prompt = editor.Prompts.ShouldHaveSingleItem();

        prompt.ShouldNotContain("1. Buffer the reads.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditCommitCannotBeWritten_StillSucceeds()
    {
        // An Edit's product is the change in the working copy, not its words, so a lost commit
        // leaves it counted, as before #196.
        using var repository = await TempRepository.NewAsync();

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\nthree\n", "Added a reader.");
        var result = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(editor),
                new CommitsThatCannotWrite(repository.Commits))
            .Build()
            .RunAsync(RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(), 2, Brief);

        result.Succeeded.ShouldBeTrue();
        result.Commit.ShouldBeNull();
        result.Detail.ShouldNotContain("no later step could read them", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterAWorkflowEdit_SendsTheEarlierEditsWords()
    {
        // A workflow Edit that follows an earlier workflow Edit, with no Review or Check between
        // them, is handed that earlier Edit's words as its previous rather than walking past it to
        // the Plan. Only an Edit a loop added is skipped; a workflow Edit is the step before this
        // one whatever its kind.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var first = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Changed the reader once.");
        var firstEdit = await new AgentStepRunnerBuilder(new TestAgentRegistry(first), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 2, Brief);

        var second = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Changed the reader twice.");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(second), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, firstEdit)), 3, Brief);

        var prompt = second.Prompts.ShouldHaveSingleItem();

        prompt.ShouldBe(AgentPrompts.Edit(Brief, "Changed the reader once."));
        prompt.ShouldContain("Changed the reader once.", Case.Sensitive);
        prompt.ShouldNotContain("1. Buffer the reads.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_WorkflowEditAfterAnEdit_SendsTheEditPrompt()
    {
        // A workflow Edit directly after a Review answers it. The workflow Edit after that one is an
        // ordinary Edit again, even when the first is named Fix: the name decides nothing. So it is
        // handed the first Edit's words and the edit prompt, and judged as an Edit, which must change
        // something (#183 §4).
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        run = run.WithStep(4, step => step with { Name = "Fix" });

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 2, Brief);

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited)), 3, Brief);

        var fix = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Buffered the reader.");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fix), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited), (3, reviewed)), 4, Brief);

        var idle = ScriptedAgent.Saying("Nothing to change.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(idle), repository.Commits).Build().RunAsync(
            After(run, (1, planned), (2, edited), (3, reviewed), (4, fixedResult)), 5, Brief);

        idle.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.Edit(Brief, "Buffered the reader."));
        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("changed no files", Case.Sensitive);
    }
}
