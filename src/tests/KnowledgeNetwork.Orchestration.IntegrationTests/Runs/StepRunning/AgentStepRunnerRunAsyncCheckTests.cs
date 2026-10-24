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

public sealed class AgentStepRunnerRunAsyncCheckTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_CheckPressesPass_Succeeds()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons, "PASS", "dotnet build\ndotnet test");
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Succeeded.ShouldBeTrue();
        result.Detail.ShouldContain("passed", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesFail_FailsInTheFailureItNamed()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons,
            "FAIL",
            "dotnet build src/KnowledgeNetwork.sln\nLeft out: nothing\nVerify: not run — the build failed",
            failures: ["Two tests in the reader suite broke."]);
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("Two tests in the reader suite broke.", Case.Sensitive);
        result.Detail.ShouldNotContain("dotnet build", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesFailWithNoFailure_SaysItNamedNoFailure()
    {
        // A FAIL with no report_finding pressed is one unnamed failure, and the board says so
        // rather than reading a command out of the reply.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons,
            "FAIL",
            "dotnet build src/KnowledgeNetwork.sln\nLeft out: nothing\nVerify: not run — the build failed");
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("it named no failure", Case.Sensitive);
        result.Detail.ShouldNotContain("dotnet build", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesNothing_FailsWhateverTheReplySays()
    {
        // A Check with no press has not answered, whatever its reply's first line says. Reading
        // silence as success is how a broken change reaches review.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("PASS\ndotnet build\ndotnet test");
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Succeeded.ShouldBeFalse();
        result.CheckVerdict.ShouldBeNull();
        result.Detail.ShouldContain("the check finished without pressing its answer", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesBlocked_ReturnsBlockedAndSaysWhy()
    {
        // The machine, not the code, stopped the check. It is not a success, and its sentence says
        // the change was not at fault so a person does not go hunting a bug that is not there.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons,
            "BLOCKED",
            "BLOCKED: Windows blocked the test host.",
            because: "Windows blocked the test host.");
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Succeeded.ShouldBeFalse();
        result.CheckVerdict.ShouldBe(CheckVerdict.Blocked);
        result.Detail.ShouldContain(
            "The check was blocked by something outside the change: Windows blocked the test host.",
            Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesBlocked_SubjectSaysBlocked()
    {
        // The commit subject says the check was blocked rather than failed, so the branch's history
        // says a machine got in the way and not that the change was wrong.
        using var repository = await TempRepository.NewAsync();

        await Run(
            repository,
            ScriptedAgent.Checking(
                AgentStepRunnerBuilder.Buttons, "BLOCKED", "BLOCKED: no SDK", because: "no SDK"),
            RunStepKind.Check);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        subject.ShouldStartWith("Blocked check #31", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesBlockedThenFail_KeepsTheLastAnswer()
    {
        // The last press counts, as it does for a reviewer's verdict: a later FAIL replaces the
        // machine block rather than leaving the run on the first answer.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [
                (CheckButton.Name, new { verdict = "BLOCKED", because = "no SDK" }),
                (CheckButton.Name, new { verdict = "FAIL" }),
            ],
            "FAIL\nReaderTests fails.");
        var result = await Run(repository, agent, RunStepKind.Check);

        result.CheckVerdict.ShouldBe(CheckVerdict.Fail);
        result.Detail.ShouldNotContain("no SDK", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckWithoutButtons_DoesNotRunTheAgent()
    {
        // As for a Review: a Check told to press buttons whose presses nobody reads would always fail
        // for no press, so it does not run at all (#420).
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Checking(AgentStepRunnerBuilder.Buttons, "PASS", "dotnet test");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithoutButtons()
            .Build()
            .RunAsync(AllKinds(repository), 4, Brief);

        result.Succeeded.ShouldBeFalse();
        result.Outcome.ShouldBe(AgentOutcome.CouldNotRun);
        result.Detail.ShouldContain("The check's buttons could not be offered, so the check did not run.", Case.Sensitive);
        agent.Prompts.ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesBlockedAtLength_CutsTheReason()
    {
        // A pasted error log on the BLOCKED line is cut as a failure name is, so the board's
        // sentence stays a sentence. It also ends in the cut's single ellipsis, not "…." — the
        // sentence rule must not add a full stop after an ellipsis.
        using var repository = await TempRepository.NewAsync();

        var reason = new string('x', 400);
        var agent = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons, "BLOCKED", "BLOCKED: " + reason, because: reason);
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Detail.ShouldContain(new string('x', 200) + "…", Case.Sensitive);
        result.Detail.ShouldNotContain(new string('x', 201), Case.Sensitive);
        result.Detail.ShouldNotContain("….", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_Check_IsOfferedSubmitCheckAndReportFinding()
    {
        using var repository = await TempRepository.NewAsync();

        IReadOnlyList<string>? tools = null;
        var agent = new ScriptedAgent(request =>
        {
            tools = ToolsOf(request);

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "dotnet test", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        });

        var result = await Run(repository, agent, RunStepKind.Check);

        result.Succeeded.ShouldBeFalse();
        tools.ShouldBe([CheckButton.Name, ReportFindingButton.Name]);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesFailAndTwoFailures_StoresBothAndTheLedgerHoldsBoth()
    {
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();
        var position = run.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Check);

        var agent = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons,
            "FAIL",
            "dotnet test",
            failures: ["ReaderTests.Buffers", "WriterTests.Flushes"]);
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, position, Brief);

        result.Succeeded.ShouldBeFalse();
        result.Findings.ShouldNotBeNull();
        result.Findings!.Reports.Count.ShouldBe(2);

        var checkedRun = After(run, (position, result));

        checkedRun.Findings.Count.ShouldBe(2);
        checkedRun.Findings.ShouldAllBe(finding => finding.Bucket == FindingBucket.MustFix);
        checkedRun.Findings.ShouldAllBe(finding => finding.Status == FindingStatus.Open);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesFailWithNoFailure_StoresOneUnnamedFailureNumberedInItsWordsFile()
    {
        // The unnamed failure is a stored press like any other, so the Fix after it is handed an ID
        // to answer and no later finding is ever given that number (#420).
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();
        var position = run.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Check);

        var agent = ScriptedAgent.Checking(AgentStepRunnerBuilder.Buttons, "FAIL", "Failures: none\ndotnet test");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, position, Brief);

        var stored = result.Findings.ShouldNotBeNull().Reports.ShouldHaveSingleItem();

        stored.Failure.ShouldBe("unnamed failure");
        stored.Bucket.ShouldBe(FindingBucket.MustFix);

        var checkedRun = After(run, (position, result));
        var finding = checkedRun.Findings.ShouldHaveSingleItem();

        finding.Failure.ShouldBe("unnamed failure");
        finding.Status.ShouldBe(FindingStatus.Open);
        FindingsLedger.NextNumber(checkedRun).ShouldBeGreaterThan(FindingsLedger.NumberIn(finding.Id)!.Value);

        // The words file names it under the same ID the store gives it.
        var file = await repository.Commits.FileAsync(
            repository.Path,
            result.Commit!,
            StepFiles.PathOf(run, run.Steps[position].Id, run.Steps[position] with { RanWith = result.RanWith }));

        file.ShouldContain($"\"id\":\"{finding.Id}\"", Case.Sensitive);
        file.ShouldContain("\"failure\":\"unnamed failure\"", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesFailuresButNoAnswer_StoresNone()
    {
        // As a Review's findings are when it gives no verdict: the presses do not count.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [(ReportFindingButton.Name, new { bucket = "MUST_FIX", what = "ReaderTests.Buffers", failure = "ReaderTests.Buffers" })],
            "FAIL\nReaderTests.Buffers");
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Succeeded.ShouldBeFalse();
        result.CheckVerdict.ShouldBeNull();
        result.Findings.ShouldBeNull();
        result.Detail.ShouldContain("the check finished without pressing its answer", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckWithAPlan_SendsThePlansText()
    {
        // The Check is the step that runs the plan's own proof, so the plan has to reach it, read
        // back out of the plan step's commit the way a Review's plan is (#219).
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var planner = ScriptedAgent.Saying(
            "1. Buffer the reads.\nVerify: node tools/parity.mjs\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        planned.Succeeded.ShouldBeTrue();

        var checker = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons, "PASS", "Verify: ran — passed\ndotnet build");
        var checkedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(checker), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 3, Brief);

        checkedResult.Succeeded.ShouldBeTrue();

        var prompt = checker.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("<plan>", Case.Sensitive);
        prompt.ShouldContain("1. Buffer the reads.", Case.Sensitive);
        prompt.ShouldContain("Verify: node tools/parity.mjs", Case.Sensitive);
        prompt.ShouldContain("Build the whole repository", Case.Sensitive);
        prompt.ShouldContain("whole test suite", Case.Sensitive);
        prompt.ShouldContain("\"Verify:\"", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckWithoutAPlan_SaysThereWasNone()
    {
        // A Check placed with no Plan step at all still runs: it is told no plan was recorded, so
        // there is no proof to run, and the reply says so rather than being handed empty tags (#219).
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var agent = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons, "PASS", "Verify: not run — no plan\ndotnet build");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, 2, Brief);

        result.Succeeded.ShouldBeTrue();

        var prompt = agent.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("(No plan was recorded for this run.)", Case.Sensitive);
        prompt.ShouldContain("\"not run — no plan\"", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckInTheLoopsNextRound_SendsThePlanToo()
    {
        // A Check the check loop inserts after a Fix runs the same proof as the first one, so it
        // finds the plan by the same lookup, past the Fix and the failed Check before it (#219).
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build()
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, BlockPart = RunStepBlockPart.Tests, Round = 1 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, BlockPart = RunStepBlockPart.Tests, Round = 1 });

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying(
            "1. Buffer the reads.\nVerify: node tools/parity.mjs\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done."));

        var firstCheck = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Checking(
                    AgentStepRunnerBuilder.Buttons, "FAIL", "FAIL\nReaderTests fails.", failures: ["ReaderTests fails."])),
                repository.Commits)
            .Build()
            .RunAsync(run, 3, Brief);

        firstCheck.Commit.ShouldNotBeNull();

        run = After(run, (3, firstCheck));
        run = await RanAsync(repository, run, 4, ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Fixed."));

        var secondChecker = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons,
            "PASS",
            "dotnet build\nLeft out: nothing\nVerify: ran — passed");
        var secondCheck = await new AgentStepRunnerBuilder(new TestAgentRegistry(secondChecker), repository.Commits)
            .Build()
            .RunAsync(run, 5, Brief);

        secondCheck.Succeeded.ShouldBeTrue(secondCheck.Detail);

        var prompt = secondChecker.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("<plan>", Case.Sensitive);
        prompt.ShouldContain("1. Buffer the reads.", Case.Sensitive);
        prompt.ShouldContain("Verify: node tools/parity.mjs", Case.Sensitive);
        prompt.ShouldNotContain("(No plan was recorded for this run.)", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPassesWithAVerifyLine_SaysItBesideThePass()
    {
        // The board's sentence, and the pull request's line for the step, carry the Check's own
        // Verify line, so "passed" is never read over a plan's check that was not run.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var agent = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons,
            "PASS",
            "dotnet build\nLeft out: nothing\nVerify: not run — needs a browser");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, 2, Brief);

        result.Succeeded.ShouldBeTrue();
        result.Detail.ShouldStartWith("The build and tests passed. Verify: not run — needs a browser. Recorded as ", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPassesWithAVerifyLineInAList_StillSaysIt()
    {
        // The reply is asked for as a numbered list, and an agent that keeps the number or bolds
        // the word has still given its Verify line.
        foreach (var verifyLine in new[]
        {
            "4. Verify: not run — needs a browser",
            "10) Verify: not run — needs a browser",
            "(4) Verify: not run — needs a browser",
            "- **Verify:** not run — needs a browser",
            "* **Verify:** not run — needs a browser",
            "• Verify: not run — needs a browser",
            "**Verify**: not run — needs a browser",
            "*Verify:* not run — needs a browser",
            "`Verify:` not run — needs a browser",
            "### Verify: not run — needs a browser",
            "4. Verify:\n   not run — needs a browser",
        })
        {
            using var repository = await TempRepository.NewAsync();
            var run = RunBuilder.WithSteps(
                    StepBuilder.Prepare(),
                    StepBuilder.Edit(),
                    StepBuilder.Check(),
                    StepBuilder.Land())
                .InDirectory(repository.Path)
                .OnBranch(RunBranch)
                .Build();

            var agent = ScriptedAgent.Checking(
                AgentStepRunnerBuilder.Buttons, "PASS", $"3. dotnet build\nLeft out: nothing\n{verifyLine}");
            var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
                .Build()
                .RunAsync(run, 2, Brief);

            result.Succeeded.ShouldBeTrue();
            result.Detail.ShouldStartWith("The build and tests passed. Verify: not run — needs a browser. Recorded as ", Case.Sensitive);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPassesWithVerifyLineTwice_SaysTheLastOne()
    {
        // The reply puts Verify last, so a Verify line quoted earlier, say from the plan, is not
        // taken for the check's own.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var agent = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons,
            "PASS",
            "Verify: npm run build\nLeft out: nothing\n4. Verify: ran — passed");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, 2, Brief);

        result.Succeeded.ShouldBeTrue();
        result.Detail.ShouldStartWith("The build and tests passed. Verify: ran — passed. Recorded as ", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPassesWithNoReadableVerifyLine_SaysItWasNotReported()
    {
        // A reply that leaves the Verify line out, leaves it empty, or only mentions it midway
        // through a sentence has not said how the plan's check went, and the pass says so rather
        // than reading as a bare "passed".
        foreach (var reply in new[]
        {
            "dotnet build",
            "dotnet build\nLeft out: nothing\n4. Verify:",
            "dotnet build\nThe plan had a Verify: line I skipped",
            "Took 4.5 seconds",
        })
        {
            using var repository = await TempRepository.NewAsync();
            var run = RunBuilder.WithSteps(
                    StepBuilder.Prepare(),
                    StepBuilder.Edit(),
                    StepBuilder.Check(),
                    StepBuilder.Land())
                .InDirectory(repository.Path)
                .OnBranch(RunBranch)
                .Build();

            var agent = ScriptedAgent.Checking(AgentStepRunnerBuilder.Buttons, "PASS", reply);
            var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
                .Build()
                .RunAsync(run, 2, Brief);

            result.Succeeded.ShouldBeTrue();
            result.Detail.ShouldStartWith("The build and tests passed. Verify: not reported. Recorded as ", Case.Sensitive);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckCommitCannotBeWritten_Fails()
    {
        // A Check's words are what a Fix after it answers, so a Check whose commit could not be
        // written fails the same way a Review does, whatever the check pressed.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Checking(AgentStepRunnerBuilder.Buttons, "PASS", "dotnet test");
        var checkedResult = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(checker),
                new CommitsThatCannotWrite(repository.Commits))
            .Build()
            .RunAsync(RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(), 4, Brief);

        checkedResult.Succeeded.ShouldBeFalse();
        checkedResult.Commit.ShouldBeNull();
        checkedResult.Detail.ShouldContain("Its words could not be sealed by a commit, so no later step could read them.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckWhoseCommitFails_HandsNoFindingsAndItsFileCarriesThem()
    {
        // The file carries the presses before the commit is tried, so a lost commit leaves the
        // branch copy but not the step's result, which no later step can reach without the commit.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons, "FAIL", "FAIL\nReaderTests fails.", failures: ["ReaderTests fails."]);
        var result = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(checker),
                new CommitsThatCannotWrite(repository.Commits))
            .Build()
            .RunAsync(RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(), 4, Brief);

        result.Findings.ShouldBeNull();

        var words = await File.ReadAllTextAsync(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c", "005-check-claude.md"));

        words.ShouldContain(StepFiles.FindingsStart, Case.Sensitive);
        words.ShouldContain("ReaderTests fails", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPressesFailAndCommitCannotBeWritten_ReturnsNoCheckVerdict()
    {
        // The Check loop goes round on a FAIL answer, but a Check that lost its words has no
        // verdict to give it, so the run does not continue into a Fix.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons, "FAIL", "FAIL\nReaderTests fails.", failures: ["ReaderTests fails."]);
        var checkedResult = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(checker),
                new CommitsThatCannotWrite(repository.Commits))
            .Build()
            .RunAsync(RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(), 4, Brief);

        checkedResult.Succeeded.ShouldBeFalse();
        checkedResult.CheckVerdict.ShouldBeNull();
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckWordsFileCannotBeWritten_FailsAndReturnsNoCheckVerdict()
    {
        // A Check that lost its words has no verdict, so a check that pressed FAIL does not send
        // the loop round; the step fails and the run stops.
        using var repository = await TempRepository.NewAsync();

        Directory.CreateDirectory(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c", "005-check-claude.md"));

        var checker = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons, "FAIL", "FAIL\nReaderTests fails.", failures: ["ReaderTests fails."]);
        var checkedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(checker), repository.Commits)
            .Build()
            .RunAsync(RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build(), 4, Brief);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        checkedResult.Succeeded.ShouldBeFalse();
        checkedResult.CheckVerdict.ShouldBeNull();
        subject.ShouldStartWith("Failed check", Case.Sensitive);
        (await repository.TrailersOfHeadAsync())["Outcome"].ShouldBe("failed");
        checkedResult.Detail.ShouldContain("Its words could not be written to its file, so no later step could read them.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckLeftNoWords_FailsWithoutAskingTheAgent()
    {
        // A fix after a check is told what the check found, so a check whose words were never
        // sealed leaves it nothing to go on. It fails without running, the way a fix after a
        // review that left no words does.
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

        var checkedRun = (await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails."))
            .WithStep(4, step => step with { Commit = null });

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(checkedRun, 5, Brief);

        fixedResult.Succeeded.ShouldBeFalse();
        fixer.Prompts.ShouldBeEmpty();
        fixedResult.Detail.ShouldContain("The check this step answers left no words", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckGivesAVerdict_ReturnsIt()
    {
        // The Check loop fixes and checks again on a FAIL and nowhere else (ADR-008), so the
        // verdict travels back as a value rather than only as a word in the step's sentence.
        using var repository = await TempRepository.NewAsync();

        var passed = await Run(
            repository,
            ScriptedAgent.Checking(AgentStepRunnerBuilder.Buttons, "PASS", "dotnet test"),
            RunStepKind.Check);
        var failed = await Run(
            repository,
            ScriptedAgent.Checking(
                AgentStepRunnerBuilder.Buttons, "FAIL", "FAIL\nReaderTests fails.", failures: ["ReaderTests fails."]),
            RunStepKind.Check);

        passed.CheckVerdict.ShouldBe(CheckVerdict.Pass);
        failed.CheckVerdict.ShouldBe(CheckVerdict.Fail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckGivesNoVerdict_ReturnsNone()
    {
        // A check with no press fails the run at once rather than going round: running it again
        // would not change anything.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying("I ran the build."), RunStepKind.Check);

        result.Succeeded.ShouldBeFalse();
        result.CheckVerdict.ShouldBeNull();
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckAgentFailsAfterPressingFail_ReturnsNoVerdict()
    {
        // Only an agent that finished has a verdict. One that crashed or timed out after pressing
        // FAIL fails the run outright; going round the loop would fix a failure nobody confirmed.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons,
            "FAIL",
            "FAIL\nReaderTests fails.",
            failures: ["ReaderTests fails."],
            outcome: AgentOutcome.Failed);
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Succeeded.ShouldBeFalse();
        result.CheckVerdict.ShouldBeNull();

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldContain("### 5. check — agent — failed", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckWritesFiles_CommitsThemApartUnderTheCheck()
    {
        // A Check was told to read and report, not edit. Its own commit holds only its words file
        // and the record, and anything else it wrote is committed apart under the check's name
        // (ADR-013 §5).
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var agent = new ScriptedAgent(async request =>
        {
            var full = Path.Combine(request.WorkingDirectory, "artifacts/report.txt");

            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllTextAsync(full, "generated");

            ScriptedAgent.Press(
                AgentStepRunnerBuilder.Buttons, request, CheckButton.Name, new { verdict = "PASS" });

            return
            [
                new AgentRunFinished(AgentOutcome.Succeeded, "dotnet test", TimeSpan.FromSeconds(4), 6, 0.2m, "session"),
            ];
        });

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, 2, Brief);

        result.Succeeded.ShouldBeTrue();
        result.FilesCommittedApart.ShouldBe(["artifacts/report.txt"]);

        var own = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD^"]);

        own.StandardOutput.ShouldContain(".kncode/runs/a3f21b9c.md", Case.Sensitive);
        own.StandardOutput.ShouldContain(".kncode/runs/a3f21b9c/003-check-claude.md", Case.Sensitive);
        own.StandardOutput.ShouldNotContain("artifacts/report.txt", Case.Sensitive);

        var apart = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        apart.StandardOutput.ShouldContain("artifacts/report.txt", Case.Sensitive);
        (await repository.MessageOfHeadAsync()).Split('\n')[0].ShouldStartWith("Files left by the check", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckChangesTheLockedList_CommitsItApartAndHoldsIt()
    {
        // The list sits in the tool's own folder, but it is not the run's bookkeeping: a Check that
        // edits it is held, as one that staged everything always was, and the commit apart carries
        // the edit its Held trailer names, so Allow keeps it and Drop restores it.
        using var repository = await TempOriginRepository.NewAsync(RunBranch);

        Directory.CreateDirectory(Path.Combine(repository.Directory, ".kncode"));
        await File.WriteAllTextAsync(
            Path.Combine(repository.Directory, LockedFiles.ListPath), "[locked]\nCLAUDE.md\n");
        await repository.Git.RunAsync(repository.Directory, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Directory, ["commit", "--message", "The list"]);

        var agent = new ScriptedAgent(async request =>
        {
            var full = Path.Combine(request.WorkingDirectory, LockedFiles.ListPath);

            await File.WriteAllTextAsync(full, "[locked]\n");

            ScriptedAgent.Press(
                AgentStepRunnerBuilder.Buttons, request, CheckButton.Name, new { verdict = "PASS" });

            return
            [
                new AgentRunFinished(AgentOutcome.Succeeded, "dotnet test", TimeSpan.FromSeconds(4), 6, 0.2m, "session"),
            ];
        });

        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithLockedFilesGuard(new LockedFilesGuard(repository.Git))
            .Build();

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Directory)
            .OnBranch(repository.Branch)
            .Build();
        var result = await runner.RunAsync(run, 2, Brief);

        result.Succeeded.ShouldBeTrue();
        result.Held.ShouldBe([LockedFiles.ListPath]);
        result.FilesCommittedApart.ShouldBe([LockedFiles.ListPath]);

        var apart = await repository.Git.RunAsync(
            repository.Directory, ["show", "--name-only", "--format=", "HEAD"]);

        apart.StandardOutput.ShouldContain(LockedFiles.ListPath, Case.Sensitive);
        (await repository.OriginHasBranchAsync(repository.Branch)).ShouldBeTrue("the held change apart never reached the remote");
    }
}
