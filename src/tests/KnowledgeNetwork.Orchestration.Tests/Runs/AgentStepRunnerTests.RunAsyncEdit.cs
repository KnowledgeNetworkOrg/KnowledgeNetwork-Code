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
    public async Task RunAsync_AgentSaysNothing_WritesThePlaceholderToItsFile()
    {
        // An empty reply is still words about the step. Leaving the file out would make "said
        // nothing" indistinguishable from "never ran".
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying(""), RunStepKind.Plan);

        var file = await repository.Commits.FileAsync(
            repository.Path, result.Commit!, ".kncode/runs/a3f21b9c/002-plan-claude.md");

        Assert.Equal("The agent said nothing.", file);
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

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Commit);
        Assert.Contains("Its words could not be written to its file.", result.Detail);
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

        Assert.Contains(
            "1. Read the card.",
            await repository.Commits.FileAsync(
                repository.Path, result.Commit!, ".kncode/runs/a3f21b9c/002-plan-claude-sonnet-5-xhigh.md"));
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
        Assert.True(
            (await Run(repository, ScriptedAgent.Saying("1. Read the card."), RunStepKind.Plan)).Succeeded);

        var meddling = ScriptedAgent.Editing(
            ".kncode/runs/a3f21b9c.md",
            "the agent scribbled over the record\n",
            "I have made all the required changes.");

        var result = await Run(repository, meddling, RunStepKind.Edit);

        Assert.False(result.Succeeded);
        Assert.Contains("changed no files", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditChangesNoFiles_Fails()
    {
        // The one guard that cannot be taken from the agent's own account of itself. An agent
        // reporting success having touched nothing is the most likely quiet failure there is.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("I have made all the required changes.");
        var result = await Run(repository, agent, RunStepKind.Edit);

        Assert.False(result.Succeeded);
        Assert.Contains("changed no files", result.Detail);

        // Still committed, so the failure can be looked at rather than guessed at.
        Assert.Equal(2, await repository.CommitCountAsync());
        Assert.Equal("failed", (await repository.TrailersOfHeadAsync())["Outcome"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditChangesFiles_ReportsSize()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\nthree\n", "Added a reader.");
        var result = await Run(repository, agent, RunStepKind.Edit);

        Assert.True(result.Succeeded);

        // Shape and size, which is the fastest honest signal about whether a card was too big.
        Assert.Contains("1 file", result.Detail);
        Assert.Contains("3 lines added", result.Detail);

        Assert.False(await repository.Commits.AnythingChangedAsync(repository.Path));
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
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Edit, RunStepKind.Land)),
        };

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        // The edit step ran and succeeded, but no commit was recorded for it.
        var afterEdit = run
            .Succeeded(1, planned.Detail)
            .Recording(1, planned.Commit, planned.SessionId)
            .Succeeded(2, "Changed 1 file, 1 line added and 0 removed in 4s.");

        var editor = ScriptedAgent.Editing("src/Other.cs", "one\n", "Done.");
        var editedResult = await Runner(repository, editor).RunAsync(afterEdit, 3, Brief);

        Assert.True(editedResult.Succeeded);

        var prompt = Assert.Single(editor.Prompts);

        Assert.DoesNotContain("1. Buffer the reads.", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditCommitCannotBeWritten_StillSucceeds()
    {
        // An Edit's product is the change in the working copy, not its words, so a lost commit
        // leaves it counted, as before #196.
        using var repository = await TempRepository.NewAsync();

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\nthree\n", "Added a reader.");
        var result = await Runner(repository, editor, new CommitsThatCannotWrite(repository.Commits))
            .RunAsync(NewRun(repository.Path), 2, Brief);

        Assert.True(result.Succeeded);
        Assert.Null(result.Commit);
        Assert.DoesNotContain("no later step could read them", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterAWorkflowEdit_SendsTheEarlierEditsWords()
    {
        // A workflow Edit that follows an earlier workflow Edit, with no Review or Check between
        // them, is handed that earlier Edit's words as its previous rather than walking past it to
        // the Plan. Only an Edit a loop added is skipped; a workflow Edit is the step before this
        // one whatever its kind.
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var first = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Changed the reader once.");
        var firstEdit = await Runner(repository, first).RunAsync(After(run, (1, planned)), 2, Brief);

        var second = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Changed the reader twice.");
        await Runner(repository, second).RunAsync(After(run, (1, planned), (2, firstEdit)), 3, Brief);

        var prompt = Assert.Single(second.Prompts);

        Assert.Equal(AgentPrompts.Edit(Brief, "Changed the reader once."), prompt);
        Assert.Contains("Changed the reader once.", prompt);
        Assert.DoesNotContain("1. Buffer the reads.", prompt);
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
        var run = NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

        run = run.WithStep(4, step => step with { Name = "Fix" });

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        var reviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await Runner(repository, reviewer).RunAsync(
            After(run, (1, planned), (2, edited)), 3, Brief);

        var fix = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Buffered the reader.");
        var fixedResult = await Runner(repository, fix).RunAsync(
            After(run, (1, planned), (2, edited), (3, reviewed)), 4, Brief);

        var idle = ScriptedAgent.Saying("Nothing to change.");
        var result = await Runner(repository, idle).RunAsync(
            After(run, (1, planned), (2, edited), (3, reviewed), (4, fixedResult)), 5, Brief);

        Assert.Equal(AgentPrompts.Edit(Brief, "Buffered the reader."), Assert.Single(idle.Prompts));
        Assert.False(result.Succeeded);
        Assert.Contains("changed no files", result.Detail);
    }
}
