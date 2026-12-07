using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncFixTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_CheckFailsWithTheLoopUnused_CommitsItsRecordAsFixRequested()
    {
        // The coordinator stores a Check that goes round as fix requested, so the record in the Check's
        // own commit says the same rather than failed.
        // The fit it proves: the record in the Check's own commit says "fix requested".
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
    public async Task RunAsync_FixChangesNoFiles_SucceedsWithNothingToFix()
    {
        // A fix that found no Must fix finding changes nothing and says so, and the step still
        // succeeds: the board's sentence is told the fix's role and that no files changed.
        // The fit it proves: a fix whose review pressed no finding still makes a commit with
        // Outcome: succeeded.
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

        var before = await BeforeTheFixSeededAsync(repository, run, reviewRaisesFindings: false);

        var fixer = ScriptedAgent.Saying("Nothing to fix.\nAssumptions: none");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(before, 4, Brief);

        fixedResult.Succeeded.ShouldBeTrue();
        fixedResult.Detail.ShouldStartWith("Nothing to fix.", Case.Sensitive);
        fixedResult.Commit.ShouldNotBeNull();
        (await repository.TrailersOfHeadAsync())["Outcome"].ShouldBe("succeeded");
    }

    [Fact]
    public async Task RunAsync_FixAnswers_HandsThemBack()
    {
        // The review's findings are seeded into its words file, which the Fix reads without the
        // findings section and is handed them as the findings block; the Fix's own press goes
        // through the button server and comes back in its result.
        // The fit it proves: the plan's and the review's words are read back from their commits into
        // the Fix's prompt, and the review's findings reach it as the findings block rather than
        // through the words.
        using var repository = new SeededRepository();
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

        var before = await BeforeTheFixSeededAsync(repository, run);

        var fixer = ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [(AnswerFindingButton.Name, new { id = "R0-1", answer = "FIXED", because = "it buffers now" })],
            "1. fixed");

        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(before, 4, Brief);

        fixedResult.Succeeded.ShouldBeTrue(fixedResult.Detail);

        var prompt = fixer.Prompts.ShouldHaveSingleItem();

        prompt.Replace("\r\n", "\n").ShouldContain(
            "<plan>\n1. Buffer the reads.\nAssumptions: none\n</plan>", Case.Sensitive);
        prompt.ShouldContain("<review>", Case.Sensitive);
        prompt.ShouldContain("1. src/Reader.cs:2 does not buffer.", Case.Sensitive);
        prompt.ShouldNotContain(StepFiles.FindingsStart, Case.Sensitive);
        prompt.ShouldContain("<finding id=\"R0-1\"", Case.Sensitive);

        fixedResult.Findings.ShouldNotBeNull();
        fixedResult.Findings!.Answers.ShouldHaveSingleItem().Id.ShouldBe("R0-1");
    }

    [Fact]
    public async Task RunAsync_FixWhoseWordsCannotBeWritten_StillHandsItsAnswersToTheStore()
    {
        // The Fix's answers are what the next Review reads as claimed fixed. A lost words file costs
        // the branch its copy, not the ledger its answers.
        // The fit it proves: a words file that cannot be written still leaves a commit and the
        // Fix's answers.
        using var repository = new SeededRepository();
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

        var before = await BeforeTheFixSeededAsync(repository, run);

        Directory.CreateDirectory(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c", "005-edit-claude.md"));

        var fixer = ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [(AnswerFindingButton.Name, new { id = "R0-1", answer = "FIXED", because = "it buffers now" })],
            "1. fixed");

        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(before, 4, Brief);

        fixedResult.Succeeded.ShouldBeTrue(fixedResult.Detail);
        fixedResult.Commit.ShouldNotBeNull();
        fixedResult.Detail.ShouldContain("Its words could not be written to its file.", Case.Sensitive);
        fixedResult.Findings.ShouldNotBeNull();
        fixedResult.Findings!.Answers.ShouldHaveSingleItem().Id.ShouldBe("R0-1");
    }

    [Fact]
    public async Task RunAsync_FixAfterACheck_OffersAnswerFinding()
    {
        // A Fix after a Check answers the failures it was handed, so it gets the answer button even
        // though the Check is not in the review loop.
        // The fit it proves: the button set reaches the agent's request, the Check's failures reach
        // the buttons, a check-fix with no changed files succeeds and the board shows its reason,
        // and its NOT_FIXED answer comes back in the result.
        using var repository = new SeededRepository();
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

        IReadOnlyList<string>? tools = null;
        var fixer = new ScriptedAgent(request =>
        {
            tools = ToolsOf(request);

            ScriptedAgent.Press(AgentStepRunnerBuilder.Buttons, request, AnswerFindingButton.Name, new
            {
                id = failure,
                answer = "NOT_FIXED",
                because = "ReaderTests is flaky and outside this card.",
            });

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(
                    AgentOutcome.Succeeded,
                    "ReaderTests is flaky and outside this card, so I changed nothing.",
                    TimeSpan.FromSeconds(2),
                    3,
                    0.1m,
                    "session")]);
        });

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);
        result.Detail.ShouldContain("Changed nothing in", Case.Sensitive);
        tools.ShouldBe([AnswerFindingButton.Name]);
        result.Findings.ShouldNotBeNull();
        result.Findings!.Answers.ShouldHaveSingleItem().Id.ShouldBe(failure);
        result.Findings.Answers.Single().Answer.ShouldBe(FindingAnswerKind.NotFixed);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckWritesAFlagLine_RaisesNoFlag()
    {
        // Only a fix answering a review raises a flag. The fix after a check is asked for none, so a
        // line that happens to look like one does not pause the run.
        // The fit it proves: the role list inside RunAsync's result leaves a FixCheck out.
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

    [Fact]
    public async Task RunAsync_FixWithoutButtons_DoesNotRunTheAgent()
    {
        // The fit it proves: the ButtonSet.Fix arm inside RunAsync, so a Fix whose buttons cannot
        // be offered does not run and says so.
        using var repository = new SeededRepository();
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

        var before = await BeforeTheFixSeededAsync(repository, run);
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

    [Fact]
    public async Task RunAsync_EditAfterAPlanReview_OffersNoFindingButtons()
    {
        // A plan review has no loop to own its fix, so the Edit that answers it is offered no
        // finding buttons: it may not answer presses the plan review never opened.
        // The fit it proves: the unowned FixReview arm inside RunAsync, where the review's words
        // still reach the agent's prompt but no button does.
        using var repository = new SeededRepository();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Review().InStage(RunStage.PlanReview),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        run = await SeededAsync(repository, run, 1, "1. Buffer the reads.\nAssumptions: none");
        run = await SeededAsync(
            repository,
            run,
            2,
            "Must fix:\n1. src/Reader.cs:2 does not buffer.",
            verdict: ReviewVerdict.Revise,
            findings: new StepFindings { Reports = [Report("R0-1")] });

        var fixer = ScriptedAgent.Saying("ReaderTests is flaky and outside this card, so I changed nothing.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(run, 3, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);

        var request = fixer.Requests.ShouldHaveSingleItem();

        request.ButtonsAddress.ShouldBeNull();
        request.Prompt.ShouldContain("1. src/Reader.cs:2 does not buffer.", Case.Sensitive);
    }
}
