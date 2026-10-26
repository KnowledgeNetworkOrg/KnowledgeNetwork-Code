using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncCheckTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_CheckPressesBlocked_ReturnsBlockedAndTheSubjectSaysBlocked()
    {
        // The machine, not the code, stopped the check. It is not a success, and its commit subject
        // says blocked rather than failed so a person does not go hunting a bug that is not there.
        // The board's own sentence is AgentStepRunnerRunAsyncAskedAgainTests' blocked second ask.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons,
            "BLOCKED",
            "BLOCKED: Windows blocked the test host.",
            because: "Windows blocked the test host.");
        var result = await Run(repository, agent, RunStepKind.Check);

        result.Succeeded.ShouldBeFalse();
        result.CheckVerdict.ShouldBe(CheckVerdict.Blocked);
        (await repository.MessageOfHeadAsync()).Split('\n')[0].ShouldStartWith("Blocked check #31", Case.Sensitive);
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
    public async Task RunAsync_CheckPassesWithAVerifyLine_SaysItBesideThePass()
    {
        // The board's sentence, and the pull request's line for the step, carry the Check's own
        // Verify line, so "passed" is never read over a plan's check that was not run. The wordings
        // that line may arrive in are StepSentenceTests' rows; this is the wiring that reaches them.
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

        page.StandardOutput.ShouldContain("### 5. check \u2014 agent \u2014 failed", Case.Sensitive);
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
