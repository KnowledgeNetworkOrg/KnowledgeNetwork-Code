using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncFixTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_CheckSaysBlocked_CommitsItsRecordAsFixRequested()
    {
        // A blocked Check moves past like a failed one the loop will carry on from: fix requested,
        // not failed, so the run reaches a Decide rather than ending.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(
            repository,
            ScriptedAgent.Checking(
                AgentStepRunnerBuilder.Buttons, "BLOCKED", "BLOCKED: no SDK", because: "no SDK"),
            RunStepKind.Check);

        result.CheckVerdict.ShouldBe(CheckVerdict.Blocked);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldContain("### 5. check — agent — fix requested", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterReview_SendsTheFixPrompt()
    {
        // The second half of the writer/reviewer loop: an Edit directly after a Review is handed
        // the review it must answer, and the plan it was made against. It is not handed the diff:
        // the findings name file and line, and the working copy is the change.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "fixed 1");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(before, 4, Brief);

        fixedResult.Succeeded.ShouldBeTrue();

        var prompt = fixer.Prompts.ShouldHaveSingleItem();

        // The prompt's own lines carry whatever the source file uses, so only the file's text is
        // pinned here: the plan step's file, inside the plan tags the fix prompt asks for.
        prompt.Replace("\r\n", "\n").ShouldContain("<plan>\n1. Buffer the reads.\nAssumptions: none\n</plan>", Case.Sensitive);

        prompt.ShouldContain("<review>", Case.Sensitive);
        prompt.ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
        prompt.ShouldContain("Fix every finding under \"Must fix\"", Case.Sensitive);
        prompt.ShouldNotContain("<change>", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterCheck_SendsTheFixAfterCheckPrompt()
    {
        // An Edit directly after a Check fixes what the check found, handed the check's reply from
        // its file. The Review further back is not what it answers, because the nearest agent step
        // before it is the Check.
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

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.\ndotnet test");

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        fixedResult.Succeeded.ShouldBeTrue();
        fixer.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.FixAfterCheck(
            Brief,
            "FAIL\nReaderTests fails.\ndotnet test",
            findings: FindingsLedger.ForStep(checkedRun, 5)));
    }

    [NeedsGitFact]
    public async Task RunAsync_TestFixOfTheReviewBlock_IsToldAReviewFollows()
    {
        // The reviews signed off, the Check run to test their Fix failed, and a lone Review will read
        // the test Fix (ADR-013 §1), so the Fix is told so rather than that it is not reviewed.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Check().InsertedBy(RunStepOrigin.ReviewLoop, 1).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Edit().Named("Fix").InsertedBy(RunStepOrigin.ReviewLoop, 2).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Check().InsertedBy(RunStepOrigin.ReviewLoop, 2).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.\ndotnet test");

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        fixedResult.Succeeded.ShouldBeTrue();
        fixer.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.FixAfterCheck(
            Brief,
            "FAIL\nReaderTests fails.\ndotnet test",
            findings: FindingsLedger.ForStep(checkedRun, 5),
            reviewFollows: true));
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckChangesNoFilesAndSaysWhy_Succeeds()
    {
        // #477: a check can fail on a flaky test, or on a test of code this change does not touch,
        // which the card may not fix. A fix that leaves it alone and says why succeeds. In a run the
        // check loop puts a Check after it, where a real failure fails again until the loop's bound.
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

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.");
        var failure = FindingsLedger.ForStep(checkedRun, 5).MustAnswer.ShouldHaveSingleItem().Id;

        var fixer = ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [(AnswerFindingButton.Name, new
            {
                id = failure,
                answer = "NOT_FIXED",
                because = "ReaderTests is flaky and outside this card.",
            })],
            "ReaderTests is flaky and outside this card, so I changed nothing.");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        fixedResult.Succeeded.ShouldBeTrue();
        fixedResult.Detail.ShouldContain("Changed nothing in", Case.Sensitive);
        fixedResult.Detail.ShouldContain("ReaderTests is flaky and outside this card", Case.Sensitive);
        fixedResult.Findings!.Answers.ShouldHaveSingleItem().Answer.ShouldBe(FindingAnswerKind.NotFixed);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckChangesNothingAndAnswersNotFixed_TheNextCheckRuns()
    {
        // The owner's rule (#477): a failure the card may not fix is left alone and answered
        // NOT_FIXED with why. The step succeeds and the Check after it runs.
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

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.");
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
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        fixedResult.Succeeded.ShouldBeTrue(fixedResult.Detail);

        var nextChecker = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons, "PASS", "dotnet test\nVerify: ran — passed");
        var nextCheck = await new AgentStepRunnerBuilder(new TestAgentRegistry(nextChecker), repository.Commits)
            .Build()
            .RunAsync(After(checkedRun, (5, fixedResult)), 6, Brief);

        nextCheck.Succeeded.ShouldBeTrue(nextCheck.Detail);
        nextCheck.CheckVerdict.ShouldBe(CheckVerdict.Pass);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheck_IsHandedOnlyTheChecksFailuresAndCannotAnswerAReviewFinding()
    {
        // The owner's rule (#420): a Fix after a Check signs off only the Check's failures. A review
        // finding still open is not in its block, its answer to it is refused, and it stays open for
        // the next Review with nothing recorded against it.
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

        var checkedRun = (await BeforeTheCheckFixAsync(repository, run, "Failures:\nReaderTests fails."))
            .WithStep(3, step => step with { Findings = new StepFindings { Reports = [Report("R1-1")] } });
        var failure = FindingsLedger.ForStep(checkedRun, 5).MustAnswer.ShouldHaveSingleItem().Id;

        var fixer = ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [
                (AnswerFindingButton.Name, new { id = "R1-1", answer = "FIXED", because = "buffered it" }),
                (AnswerFindingButton.Name, new { id = failure, answer = "FIXED", because = "fixed the reader" }),
            ],
            "Fixed the reader.");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        fixedResult.Succeeded.ShouldBeTrue(fixedResult.Detail);
        fixer.Prompts.Single().ShouldContain(failure, Case.Sensitive);
        fixer.Prompts.Single().ShouldNotContain("R1-1", Case.Sensitive);
        fixedResult.Findings.ShouldNotBeNull().Answers.ShouldHaveSingleItem().Id.ShouldBe(failure);

        var review = After(checkedRun, (5, fixedResult)).Findings.Single(finding => finding.Id == "R1-1");

        review.Status.ShouldBe(FindingStatus.Open);
        review.History.ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckChangesNoFilesAndSaysNothing_Fails()
    {
        // Changing nothing is a fix's answer only when it gives one: an agent that exits succeeded
        // with no closing words did not answer the check.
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

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.");

        var fixedResult = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("")),
                repository.Commits)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        fixedResult.Succeeded.ShouldBeFalse();
        fixedResult.Detail.ShouldContain("said nothing", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckOpensWithNothingToFix_ShowsItsReason()
    {
        // The board's short "Nothing to fix." is for a fix answering a review with no findings. Over
        // a failed Check it would hide why the fixer left the failure alone, so the reason is shown.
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

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.");

        var fixer = ScriptedAgent.Saying("Nothing to fix: ReaderTests is flaky and outside this card.");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        fixedResult.Succeeded.ShouldBeTrue();
        fixedResult.Detail.ShouldContain("Changed nothing in", Case.Sensitive);
        fixedResult.Detail.ShouldContain("ReaderTests is flaky and outside this card", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckWritesAFlagLine_RaisesNoFlag()
    {
        // Only a fix answering a review raises a flag. The fix after a check is asked for none, so a
        // line that happens to look like one does not pause the run.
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

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.");

        var fixer = ScriptedAgent.Saying("I changed nothing.\n\nFLAG: scope: Should the flaky test be fixed here?");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        fixedResult.Succeeded.ShouldBeTrue();
        fixedResult.Flag.ShouldBeNull();
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckFailsWithTheLoopUnused_CommitsItsRecordAsFixRequested()
    {
        // The coordinator stores a Check that goes round as fix requested, so the record in the Check's
        // own commit says the same rather than failed.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(
            repository,
            ScriptedAgent.Checking(
                AgentStepRunnerBuilder.Buttons, "FAIL", "FAIL\nReaderTests fails.", failures: ["ReaderTests fails."]),
            RunStepKind.Check);

        result.CheckVerdict.ShouldBe(CheckVerdict.Fail);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldContain("### 5. check — agent — fix requested", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckFailsAtItsBound_CommitsItsRecordAsFixRequested()
    {
        // #195: a Check that said FAIL with its loop's bound used up is recorded as fix requested
        // too, because the run moves past it to a Decide rather than failing.
        using var repository = await TempRepository.NewAsync();

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build()
            .WithStep(3, step => step with { Origin = RunStepOrigin.LandLoop, Round = LoopRules.DefaultLimit });

        var agent = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons, "FAIL", "FAIL\nReaderTests fails.", failures: ["ReaderTests fails."]);

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, 3, Brief);

        result.Succeeded.ShouldBeFalse();
        result.CheckVerdict.ShouldBe(CheckVerdict.Fail);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldContain("### 4. check — agent — fix requested", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixChangesNoFiles_SucceedsWithNothingToFix()
    {
        // A fix that found no Must fix finding changes nothing and says so. That is the step's own
        // behaviour, not a condition on the list: an ordinary Edit that changes nothing still fails.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying("Nothing to fix.\nAssumptions: none");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(before, 4, Brief);

        fixedResult.Succeeded.ShouldBeTrue();
        fixedResult.Detail.ShouldContain("Nothing to fix", Case.Sensitive);
        fixedResult.Commit.ShouldNotBeNull();
        (await repository.TrailersOfHeadAsync())["Outcome"].ShouldBe("succeeded");
    }

    [NeedsGitFact]
    public async Task RunAsync_FixChangesNoFilesButDeclined_SaysWhatItSaid()
    {
        // The fix prompt lets a finding be declined with a reason, and a fix that declines every
        // finding also changes no files. The board must not call that "nothing to fix": it says
        // the step changed nothing and repeats the fixer's own first line.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying("1. not fixed: I disagree.\nAssumptions: none");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(before, 4, Brief);

        fixedResult.Succeeded.ShouldBeTrue();
        fixedResult.Detail.ShouldContain("Changed nothing in 2s", Case.Sensitive);

        // The agent's line already ends in a period, so the sentence carries exactly one before
        // the commit it is recorded as.
        fixedResult.Detail.ShouldContain("I disagree. Recorded as", Case.Sensitive);
        fixedResult.Detail.ShouldNotContain("Nothing to fix", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixDeclinesWithTheWords_SaysWhatItSaid()
    {
        // A decline reason is free text and may itself mention fixing nothing. The claim is read
        // from the reply's first line, where the prompt puts it, so the phrase inside a reason does
        // not turn a declined finding into "Nothing to fix." and drop it from the board.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying(
            "1. not fixed: the loop already buffers, so there is nothing to fix.\nAssumptions: none");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(before, 4, Brief);

        fixedResult.Succeeded.ShouldBeTrue();
        fixedResult.Detail.ShouldContain("Changed nothing in 2s", Case.Sensitive);
        fixedResult.Detail.ShouldContain("the loop already buffers", Case.Sensitive);
        fixedResult.Detail.ShouldNotContain("Nothing to fix.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixSaidNothing_Fails()
    {
        // A fix that changed no files is a success only when it actually replied: an agent that
        // exits succeeded with no closing words did not answer the review, and reading that as
        // "nothing to fix" is how a finding reaches a pull request unaddressed.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var before = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying("");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(before, 4, Brief);

        fixedResult.Succeeded.ShouldBeFalse();
        fixedResult.Detail.ShouldContain("said nothing", Case.Sensitive);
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
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        run = run.WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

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

        var flagger = ScriptedAgent.Saying("FLAG: test-contract: may I change the promised test?");
        var flagged = await new AgentStepRunnerBuilder(new TestAgentRegistry(flagger), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited), (3, reviewed)), 4, Brief);

        var review = "Must fix:\n1. src/Reader.cs:2 does not buffer.";
        var answer = "Leave the test alone.";
        var decided = await AnsweredAsync(
            repository, After(run, (1, planned), (2, edited), (3, reviewed), (4, flagged)), 5, answer);

        var fixer = ScriptedAgent.Saying("1. not fixed: the person said to leave it.\nAssumptions: none");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(decided, 6, Brief);

        fixer.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.Fix(Brief, "1. Buffer the reads.\nAssumptions: none", review, answer));
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAnsweringAReview_OffersAnswerFinding()
    {
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var before = await BeforeTheFixAsync(repository, run);

        IReadOnlyList<string>? tools = null;
        var fixer = new ScriptedAgent(request =>
        {
            tools = ToolsOf(request);

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "Nothing to fix.", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        });

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(before, 4, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);
        tools.ShouldBe([AnswerFindingButton.Name]);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterACheck_OffersAnswerFinding()
    {
        // A Fix after a Check answers the failures it was handed, so it gets the answer button even
        // though the Check is not in the review loop.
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

        var checkedRun = await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails.");

        IReadOnlyList<string>? tools = null;
        var fixer = new ScriptedAgent(request =>
        {
            tools = ToolsOf(request);

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "Fixed it.", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        });

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);
        tools.ShouldBe([AnswerFindingButton.Name]);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAnswers_HandsThemBack()
    {
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var planned = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none")),
                repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var edited = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.")),
                repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 2, Brief);

        var reviewer = ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [
                (ReportFindingButton.Name, new
                {
                    bucket = "MUST_FIX",
                    what = "the reader does not buffer",
                    file = "src/Reader.cs",
                    line = 2,
                    breaks = "the card asks for buffering",
                }),
                (VerdictButton.Name, new { verdict = "REVISE" }),
            ],
            "Must fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited)), 3, Brief);

        reviewed.Succeeded.ShouldBeTrue(reviewed.Detail);

        var fixer = ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [(AnswerFindingButton.Name, new { id = "R0-1", answer = "FIXED", because = "it buffers now" })],
            "1. fixed");

        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited), (3, reviewed)), 4, Brief);

        fixedResult.Succeeded.ShouldBeTrue(fixedResult.Detail);
        fixedResult.Findings.ShouldNotBeNull();
        fixedResult.Findings!.Answers.ShouldHaveSingleItem().Id.ShouldBe("R0-1");
    }

    [NeedsGitFact]
    public async Task RunAsync_FixWithoutButtons_DoesNotRunTheAgent()
    {
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var before = await BeforeTheFixAsync(repository, run);
        var fixer = ScriptedAgent.Saying("Nothing to fix.");

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .WithoutButtons()
            .Build()
            .RunAsync(before, 4, Brief);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain(
            "The fix's finding buttons could not be offered, so the fix did not run.", Case.Sensitive);
        fixer.Prompts.ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterAPlanReview_OffersNoFindingButtons()
    {
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Plan(),
                StepBuilder.Review().InStage(RunStage.PlanReview),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var planned = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none")),
                repository.Commits)
            .Build()
            .RunAsync(run, 0, Brief);

        var reviewed = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.")),
                repository.Commits)
            .Build()
            .RunAsync(After(run, (0, planned)), 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(After(run, (0, planned), (1, reviewed)), 2, Brief);

        edited.Succeeded.ShouldBeTrue(edited.Detail);
        editor.Requests.ShouldHaveSingleItem().ButtonsAddress.ShouldBeNull();
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterAReviewThatPressedFindings_IsNotHandedTheFindingsSection()
    {
        // The review's words file ends with its pressed findings; the Fix reads the review's words
        // without them, and is handed the findings as the open-findings block instead.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var planned = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none")),
                repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var edited = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.")),
                repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 2, Brief);

        var reviewer = ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [
                (ReportFindingButton.Name, new
                {
                    bucket = "MUST_FIX",
                    what = "the reader does not buffer",
                    file = "src/Reader.cs",
                    line = 2,
                    breaks = "the card asks for buffering",
                }),
                (VerdictButton.Name, new { verdict = "REVISE" }),
            ],
            "Must fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited)), 3, Brief);

        reviewed.Succeeded.ShouldBeTrue(reviewed.Detail);

        var fixer = ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [(AnswerFindingButton.Name, new { id = "R0-1", answer = "FIXED", because = "it buffers now" })],
            "1. fixed");

        await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited), (3, reviewed)), 4, Brief);

        var prompt = fixer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldNotContain(StepFiles.FindingsStart, Case.Sensitive);
        prompt.ShouldContain("<finding id=\"R0-1\"", Case.Sensitive);
        prompt.ShouldContain("1. src/Reader.cs:2 does not buffer.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixWhoseWordsCannotBeWritten_StillHandsItsAnswersToTheStore()
    {
        // The Fix's answers are what the next Review reads as claimed fixed. A lost words file costs
        // the branch its copy, not the ledger its answers.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var planned = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none")),
                repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var edited = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.")),
                repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 2, Brief);

        var reviewer = ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [
                (ReportFindingButton.Name, new
                {
                    bucket = "MUST_FIX",
                    what = "the reader does not buffer",
                    file = "src/Reader.cs",
                    line = 2,
                    breaks = "the card asks for buffering",
                }),
                (VerdictButton.Name, new { verdict = "REVISE" }),
            ],
            "Must fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited)), 3, Brief);

        Directory.CreateDirectory(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c", "005-edit-claude.md"));

        var fixer = ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [(AnswerFindingButton.Name, new { id = "R0-1", answer = "FIXED", because = "it buffers now" })],
            "1. fixed");

        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited), (3, reviewed)), 4, Brief);

        fixedResult.Succeeded.ShouldBeTrue(fixedResult.Detail);
        fixedResult.Commit.ShouldNotBeNull();
        fixedResult.Detail.ShouldContain("Its words could not be written to its file.", Case.Sensitive);
        fixedResult.Findings.ShouldNotBeNull();
        fixedResult.Findings!.Answers.ShouldHaveSingleItem().Id.ShouldBe("R0-1");
    }
}
