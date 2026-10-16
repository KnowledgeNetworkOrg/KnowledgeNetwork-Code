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
    public async Task RunAsync_CheckSaysBlocked_CommitsItsRecordAsFixRequested()
    {
        // A blocked Check moves past like a failed one the loop will carry on from: fix requested,
        // not failed, so the run reaches a Decide rather than ending.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying("BLOCKED: no SDK"), RunStepKind.Check);

        Assert.Equal(CheckVerdict.Blocked, result.CheckVerdict);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains("### 5. check — agent — fix requested", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterReview_SendsTheFixPrompt()
    {
        // The second half of the writer/reviewer loop: an Edit directly after a Review is handed
        // the review it must answer, and the plan it was made against. It is not handed the diff:
        // the findings name file and line, and the working copy is the change.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAFix(repository.Path);

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "fixed 1");
        var fixedResult = await Runner(repository, fixer).RunAsync(before, 4, Brief);

        Assert.True(fixedResult.Succeeded);

        var prompt = Assert.Single(fixer.Prompts);

        // The prompt's own lines carry whatever the source file uses, so only the file's text is
        // pinned here: the plan step's file, inside the plan tags the fix prompt asks for.
        Assert.Contains(
            "<plan>\n1. Buffer the reads.\nAssumptions: none\n</plan>",
            prompt.Replace("\r\n", "\n"));

        Assert.Contains("<review>", prompt);
        Assert.Contains("src/Reader.cs:2 does not buffer.", prompt);
        Assert.Contains("Fix every finding under \"Must fix\"", prompt);
        Assert.DoesNotContain("<change>", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterCheck_SendsTheFixAfterCheckPrompt()
    {
        // An Edit directly after a Check fixes what the check found, handed the check's reply from
        // its file. The Review further back is not what it answers, because the nearest agent step
        // before it is the Check.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAReviewCheckThenEdit(repository.Path);

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.\ndotnet test");

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        var fixedResult = await Runner(repository, fixer).RunAsync(checkedRun, 5, Brief);

        Assert.True(fixedResult.Succeeded);
        Assert.Equal(
            AgentPrompts.FixAfterCheck(Brief, "FAIL\nReaderTests fails.\ndotnet test"),
            Assert.Single(fixer.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckChangesNoFilesAndSaysWhy_Succeeds()
    {
        // #477: a check can fail on a flaky test, or on a test of code this change does not touch,
        // which the card may not fix. A fix that leaves it alone and says why succeeds. In a run the
        // check loop puts a Check after it, where a real failure fails again until the loop's bound.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAReviewCheckThenEdit(repository.Path);

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.");

        var fixer = ScriptedAgent.Saying("ReaderTests is flaky and outside this card, so I changed nothing.");
        var fixedResult = await Runner(repository, fixer).RunAsync(checkedRun, 5, Brief);

        Assert.True(fixedResult.Succeeded);
        Assert.Contains("Changed nothing in", fixedResult.Detail);
        Assert.Contains("ReaderTests is flaky and outside this card", fixedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckChangesNoFilesAndSaysNothing_Fails()
    {
        // Changing nothing is a fix's answer only when it gives one: an agent that exits succeeded
        // with no closing words did not answer the check.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAReviewCheckThenEdit(repository.Path);

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.");

        var fixedResult = await Runner(repository, ScriptedAgent.Saying("")).RunAsync(checkedRun, 5, Brief);

        Assert.False(fixedResult.Succeeded);
        Assert.Contains("said nothing", fixedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckOpensWithNothingToFix_ShowsItsReason()
    {
        // The board's short "Nothing to fix." is for a fix answering a review with no findings. Over
        // a failed Check it would hide why the fixer left the failure alone, so the reason is shown.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAReviewCheckThenEdit(repository.Path);

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.");

        var fixer = ScriptedAgent.Saying("Nothing to fix: ReaderTests is flaky and outside this card.");
        var fixedResult = await Runner(repository, fixer).RunAsync(checkedRun, 5, Brief);

        Assert.True(fixedResult.Succeeded);
        Assert.Contains("Changed nothing in", fixedResult.Detail);
        Assert.Contains("ReaderTests is flaky and outside this card", fixedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckWritesAFlagLine_RaisesNoFlag()
    {
        // Only a fix answering a review raises a flag. The fix after a check is asked for none, so a
        // line that happens to look like one does not pause the run.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAReviewCheckThenEdit(repository.Path);

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.");

        var fixer = ScriptedAgent.Saying("I changed nothing.\n\nFLAG: scope: Should the flaky test be fixed here?");
        var fixedResult = await Runner(repository, fixer).RunAsync(checkedRun, 5, Brief);

        Assert.True(fixedResult.Succeeded);
        Assert.Null(fixedResult.Flag);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckFailsWithTheLoopUnused_CommitsItsRecordAsFixRequested()
    {
        // The coordinator stores a Check that goes round as fix requested, so the record in the Check's
        // own commit says the same rather than failed.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying("FAIL\nReaderTests fails."), RunStepKind.Check);

        Assert.Equal(CheckVerdict.Fail, result.CheckVerdict);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains("### 5. check — agent — fix requested", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckFailsAtItsBound_CommitsItsRecordAsFixRequested()
    {
        // #195: a Check that said FAIL with its loop's bound used up is recorded as fix requested
        // too, because the run moves past it to a Decide rather than failing.
        using var repository = await TempRepository.NewAsync();

        var run = (NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
        })
            .WithStep(3, step => step with { Origin = RunStepOrigin.CheckLoop, Round = LoopRules.Check.Limit!.Value });

        var agent = ScriptedAgent.Saying("FAIL\nReaderTests fails.");

        var result = await Runner(repository, agent).RunAsync(run, 3, Brief);

        Assert.False(result.Succeeded);
        Assert.Equal(CheckVerdict.Fail, result.CheckVerdict);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains("### 4. check — agent — fix requested", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixChangesNoFiles_SucceedsWithNothingToFix()
    {
        // A fix that found no Must fix finding changes nothing and says so. That is the step's own
        // behaviour, not a condition on the list: an ordinary Edit that changes nothing still fails.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAFix(repository.Path);

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying("Nothing to fix.\nAssumptions: none");
        var fixedResult = await Runner(repository, fixer).RunAsync(before, 4, Brief);

        Assert.True(fixedResult.Succeeded);
        Assert.Contains("Nothing to fix", fixedResult.Detail);
        Assert.NotNull(fixedResult.Commit);
        Assert.Equal("succeeded", (await repository.TrailersOfHeadAsync())["Outcome"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixChangesNoFilesButDeclined_SaysWhatItSaid()
    {
        // The fix prompt lets a finding be declined with a reason, and a fix that declines every
        // finding also changes no files. The board must not call that "nothing to fix": it says
        // the step changed nothing and repeats the fixer's own first line.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAFix(repository.Path);

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying("1. not fixed: I disagree.\nAssumptions: none");
        var fixedResult = await Runner(repository, fixer).RunAsync(before, 4, Brief);

        Assert.True(fixedResult.Succeeded);
        Assert.Contains("Changed nothing in 2s", fixedResult.Detail);

        // The agent's line already ends in a period, so the sentence carries exactly one before
        // the commit it is recorded as.
        Assert.Contains("I disagree. Recorded as", fixedResult.Detail);
        Assert.DoesNotContain("Nothing to fix", fixedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixDeclinesWithTheWords_SaysWhatItSaid()
    {
        // A decline reason is free text and may itself mention fixing nothing. The claim is read
        // from the reply's first line, where the prompt puts it, so the phrase inside a reason does
        // not turn a declined finding into "Nothing to fix." and drop it from the board.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAFix(repository.Path);

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying(
            "1. not fixed: the loop already buffers, so there is nothing to fix.\nAssumptions: none");
        var fixedResult = await Runner(repository, fixer).RunAsync(before, 4, Brief);

        Assert.True(fixedResult.Succeeded);
        Assert.Contains("Changed nothing in 2s", fixedResult.Detail);
        Assert.Contains("the loop already buffers", fixedResult.Detail);
        Assert.DoesNotContain("Nothing to fix.", fixedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixSaidNothing_Fails()
    {
        // A fix that changed no files is a success only when it actually replied: an agent that
        // exits succeeded with no closing words did not answer the review, and reading that as
        // "nothing to fix" is how a finding reaches a pull request unaddressed.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAFix(repository.Path);

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying("");
        var fixedResult = await Runner(repository, fixer).RunAsync(before, 4, Brief);

        Assert.False(fixedResult.Succeeded);
        Assert.Contains("said nothing", fixedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterAFixThatFlagged_SendsTheFixPrompt()
    {
        // A Fix that raised a flag and was answered with Continue with feedback has the new Fix
        // inserted after it, so the nearest earlier agent step is the flagging Fix — itself an Edit —
        // rather than the Review. The new Fix must still answer the Review: it is handed the Review's
        // Must fix findings, not the flagging Fix's words, and it is judged as a fix that may change
        // nothing.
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
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

        run = run.WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        var reviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await Runner(repository, reviewer).RunAsync(
            After(run, (1, planned), (2, edited)), 3, Brief);

        var flagger = ScriptedAgent.Saying("FLAG: test-contract: may I change the promised test?");
        var flagged = await Runner(repository, flagger).RunAsync(
            After(run, (1, planned), (2, edited), (3, reviewed)), 4, Brief);

        var review = "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.";
        var answer = "Leave the test alone.";
        var decided = await AnsweredAsync(
            repository, After(run, (1, planned), (2, edited), (3, reviewed), (4, flagged)), 5, answer);

        var fixer = ScriptedAgent.Saying("1. not fixed: the person said to leave it.\nAssumptions: none");
        await Runner(repository, fixer).RunAsync(decided, 6, Brief);

        Assert.Equal(
            AgentPrompts.Fix(Brief, "1. Buffer the reads.\nAssumptions: none", review, answer),
            Assert.Single(fixer.Prompts));
    }
}
