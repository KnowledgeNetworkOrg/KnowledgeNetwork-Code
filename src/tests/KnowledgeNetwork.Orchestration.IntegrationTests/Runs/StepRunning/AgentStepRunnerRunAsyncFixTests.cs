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
        // The fit it proves: a fix that changes nothing still makes a commit with Outcome: succeeded.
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
        fixedResult.Detail.ShouldStartWith("Nothing to fix.", Case.Sensitive);
        fixedResult.Commit.ShouldNotBeNull();
        (await repository.TrailersOfHeadAsync())["Outcome"].ShouldBe("succeeded");
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAnswers_HandsThemBack()
    {
        // A reviewer's pressed findings are written into its real words file; the Fix reads that
        // file without the findings section and is handed them as the findings block; the Fix's own
        // press comes back in its result.
        // The fit it proves: the plan's and the review's words are read back from real commits into
        // the Fix's prompt, and a press travels through the real words file and back out.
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

    [NeedsGitFact]
    public async Task RunAsync_FixWhoseWordsCannotBeWritten_StillHandsItsAnswersToTheStore()
    {
        // The Fix's answers are what the next Review reads as claimed fixed. A lost words file costs
        // the branch its copy, not the ledger its answers.
        // The fit it proves: a real words file that cannot be written still leaves a commit and the
        // Fix's answers.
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

    [NeedsGitFact]
    public async Task RunAsync_FixAfterACheck_OffersAnswerFinding()
    {
        // A Fix after a Check answers the failures it was handed, so it gets the answer button even
        // though the Check is not in the review loop.
        // The fit it proves: the button set reaches the agent's request, the Check's failures reach
        // the buttons, a check-fix with no changed files succeeds and the board shows its reason,
        // and its NOT_FIXED answer comes back in the result.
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

    [NeedsGitFact]
    public async Task RunAsync_FixWithoutButtons_DoesNotRunTheAgent()
    {
        // The fit it proves: the ButtonSet.Fix arm inside RunAsync, so a Fix whose buttons cannot
        // be offered does not run and says so.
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
    public async Task RunAsync_FixAnsweringAReview_OffersAnswerFinding()
    {
        // The fit it proves: a Fix answering a review is offered the Answer-finding button.
        // Keep: covered by #652's ButtonsFor table, fold after it merges.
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
    public async Task RunAsync_EditAfterAPlanReview_OffersNoFindingButtons()
    {
        // The fit it proves: a plain Edit after a plan's review is offered no finding buttons.
        // Keep: covered by #652's ButtonsFor table, fold after it merges.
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
}
