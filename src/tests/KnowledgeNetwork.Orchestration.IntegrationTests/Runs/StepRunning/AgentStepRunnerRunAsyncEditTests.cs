using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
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

        var before = await repository.CommitCountAsync();
        var meddling = ScriptedAgent.Editing(
            ".kncode/runs/a3f21b9c.md",
            "the agent scribbled over the record\n",
            "I have made all the required changes.");

        var result = await Run(repository, meddling, RunStepKind.Edit);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("changed no files", Case.Sensitive);

        // Still committed, so the failure can be looked at.
        (await repository.CommitCountAsync()).ShouldBe(before + 1);
        (await repository.MessageOfHeadAsync()).Split('\n')[0].ShouldStartWith("Failed to change", Case.Sensitive);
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
}
