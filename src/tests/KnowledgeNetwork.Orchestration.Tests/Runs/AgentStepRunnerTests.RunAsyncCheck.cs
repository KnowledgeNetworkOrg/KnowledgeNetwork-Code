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
    public async Task RunAsync_CheckSaysPass_Succeeds()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("PASS\ndotnet build\ndotnet test");
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.True(result.Succeeded);
        Assert.Contains("passed", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFail_FailsInAgentsWords()
    {
        // A bare FAIL names nothing, so the sentence a person reads carries the item 2 line the
        // check wrote rather than the verdict word, and the commands and Verify line below it are
        // not mistaken for the failure.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying(
            "FAIL\nTwo tests in the reader suite broke.\n" +
            "dotnet build src/KnowledgeNetwork.sln\nLeft out: nothing\n" +
            "Verify: not run — the build failed");
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("Two tests in the reader suite broke.", result.Detail);
        Assert.DoesNotContain("dotnet build", result.Detail);
        Assert.DoesNotContain("FAIL", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysNeither_Fails()
    {
        // An agent that ignored the one instruction about its reply has not demonstrated a
        // passing build, and reading silence as success is how a broken change reaches review.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("I had a look around the repository and it seems fine.");
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("did not say whether the check passed", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysBlocked_ReturnsBlockedAndSaysWhy()
    {
        // The machine, not the code, stopped the check. It is not a success, and its sentence says
        // the change was not at fault so a person does not go hunting a bug that is not there.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("BLOCKED: Windows blocked the test host.");
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Equal(CheckVerdict.Blocked, result.CheckVerdict);
        Assert.Contains(
            "The check was blocked by something outside the change: Windows blocked the test host.",
            result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysBlocked_SubjectSaysBlocked()
    {
        // The commit subject says the check was blocked rather than failed, so the branch's history
        // says a machine got in the way and not that the change was wrong.
        using var repository = await TempRepository.NewAsync();

        await Run(repository, ScriptedAgent.Saying("BLOCKED: no SDK"), RunStepKind.Check);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.StartsWith("Blocked check #31", subject);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysBlockedThenFail_ReturnsBlocked()
    {
        // The first verdict line wins, so a later FAIL cannot turn a machine block into a code
        // failure the loop would try to fix.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("BLOCKED: no SDK\nFAIL\nReaderTests fails.");
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.Equal(CheckVerdict.Blocked, result.CheckVerdict);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysBlockedAtLength_CutsTheReason()
    {
        // A pasted error log on the BLOCKED line is cut as a FAIL's line is, so the board's
        // sentence stays a sentence. It also ends in the cut's single ellipsis, not "…." — the
        // sentence rule must not add a full stop after an ellipsis.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("BLOCKED: " + new string('x', 400));
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.Contains(new string('x', 200) + "…", result.Detail);
        Assert.DoesNotContain(new string('x', 201), result.Detail);
        Assert.DoesNotContain("….", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckWithAPlan_SendsThePlansText()
    {
        // The Check is the step that runs the plan's own proof, so the plan has to reach it, read
        // back out of the plan step's commit the way a Review's plan is (#219).
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
        };

        var planner = ScriptedAgent.Saying(
            "1. Buffer the reads.\nVerify: node tools/parity.mjs\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        var checker = ScriptedAgent.Saying("PASS\nVerify: ran — passed\ndotnet build");
        var checkedResult = await Runner(repository, checker).RunAsync(After(run, (1, planned)), 3, Brief);

        Assert.True(checkedResult.Succeeded);

        var prompt = Assert.Single(checker.Prompts);

        Assert.Contains("<plan>", prompt);
        Assert.Contains("1. Buffer the reads.", prompt);
        Assert.Contains("Verify: node tools/parity.mjs", prompt);
        Assert.Contains("Build the whole repository", prompt);
        Assert.Contains("whole test suite", prompt);
        Assert.Contains("\"Verify:\"", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckWithoutAPlan_SaysThereWasNone()
    {
        // A Check placed with no Plan step at all still runs: it is told no plan was recorded, so
        // there is no proof to run, and the reply says so rather than being handed empty tags (#219).
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
        };

        var agent = ScriptedAgent.Saying("PASS\nVerify: not run — no plan\ndotnet build");
        var result = await Runner(repository, agent).RunAsync(run, 2, Brief);

        Assert.True(result.Succeeded);

        var prompt = Assert.Single(agent.Prompts);

        Assert.Contains("(No plan was recorded for this run.)", prompt);
        Assert.Contains("\"not run — no plan\"", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckInTheLoopsNextRound_SendsThePlanToo()
    {
        // A Check the check loop inserts after a Fix runs the same proof as the first one, so it
        // finds the plan by the same lookup, past the Fix and the failed Check before it (#219).
        using var repository = await TempRepository.NewAsync();
        var run = (NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.CheckLoop, Round = 1 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.CheckLoop, Round = 1 });

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying(
            "1. Buffer the reads.\nVerify: node tools/parity.mjs\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done."));

        var firstCheck = await Runner(repository, ScriptedAgent.Saying("FAIL\nReaderTests fails."))
            .RunAsync(run, 3, Brief);

        Assert.NotNull(firstCheck.Commit);

        run = After(run, (3, firstCheck));
        run = await RanAsync(repository, run, 4, ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Fixed."));

        var secondChecker = ScriptedAgent.Saying("PASS\ndotnet build\nLeft out: nothing\nVerify: ran — passed");
        var secondCheck = await Runner(repository, secondChecker).RunAsync(run, 5, Brief);

        Assert.True(secondCheck.Succeeded, secondCheck.Detail);

        var prompt = Assert.Single(secondChecker.Prompts);

        Assert.Contains("<plan>", prompt);
        Assert.Contains("1. Buffer the reads.", prompt);
        Assert.Contains("Verify: node tools/parity.mjs", prompt);
        Assert.DoesNotContain("(No plan was recorded for this run.)", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPassesWithAVerifyLine_SaysItBesideThePass()
    {
        // The board's sentence, and the pull request's line for the step, carry the Check's own
        // Verify line, so "passed" is never read over a plan's check that was not run.
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
        };

        var agent = ScriptedAgent.Saying(
            "PASS\ndotnet build\nLeft out: nothing\nVerify: not run — needs a browser");
        var result = await Runner(repository, agent).RunAsync(run, 2, Brief);

        Assert.True(result.Succeeded);
        Assert.StartsWith(
            "The build and tests passed. Verify: not run — needs a browser. Recorded as ",
            result.Detail);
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
            var run = NewRun(repository.Path) with
            {
                Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
            };

            var agent = ScriptedAgent.Saying($"PASS\n3. dotnet build\nLeft out: nothing\n{verifyLine}");
            var result = await Runner(repository, agent).RunAsync(run, 2, Brief);

            Assert.True(result.Succeeded);
            Assert.StartsWith(
                "The build and tests passed. Verify: not run — needs a browser. Recorded as ",
                result.Detail);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPassesWithVerifyLineTwice_SaysTheLastOne()
    {
        // The reply puts Verify last, so a Verify line quoted earlier, say from the plan, is not
        // taken for the check's own.
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
        };

        var agent = ScriptedAgent.Saying(
            "PASS\nVerify: npm run build\nLeft out: nothing\n4. Verify: ran — passed");
        var result = await Runner(repository, agent).RunAsync(run, 2, Brief);

        Assert.True(result.Succeeded);
        Assert.StartsWith("The build and tests passed. Verify: ran — passed. Recorded as ", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckPassesWithNoReadableVerifyLine_SaysItWasNotReported()
    {
        // A reply that leaves the Verify line out, leaves it empty, or only mentions it midway
        // through a sentence has not said how the plan's check went, and the pass says so rather
        // than reading as a bare "passed".
        foreach (var reply in new[]
        {
            "PASS\ndotnet build",
            "PASS\ndotnet build\nLeft out: nothing\n4. Verify:",
            "PASS\ndotnet build\nThe plan had a Verify: line I skipped",
            "PASS\nTook 4.5 seconds",
        })
        {
            using var repository = await TempRepository.NewAsync();
            var run = NewRun(repository.Path) with
            {
                Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
            };

            var agent = ScriptedAgent.Saying(reply);
            var result = await Runner(repository, agent).RunAsync(run, 2, Brief);

            Assert.True(result.Succeeded);
            Assert.StartsWith(
                "The build and tests passed. Verify: not reported. Recorded as ", result.Detail);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckCommitCannotBeWritten_Fails()
    {
        // A Check's words are what a Fix after it answers, so a Check whose commit could not be
        // written fails the same way a Review does, whatever the check said.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying("PASS\ndotnet test");
        var checkedResult = await Runner(repository, checker, new CommitsThatCannotWrite(repository.Commits))
            .RunAsync(NewRun(repository.Path), 4, Brief);

        Assert.False(checkedResult.Succeeded);
        Assert.Null(checkedResult.Commit);
        Assert.Contains(
            "Its words could not be sealed by a commit, so no later step could read them.", checkedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFailAndCommitCannotBeWritten_ReturnsNoCheckVerdict()
    {
        // The Check loop goes round on a FAIL verdict, but a Check that lost its words has no
        // verdict to give it, so the run does not continue into a Fix.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying("FAIL\nReaderTests fails.");
        var checkedResult = await Runner(repository, checker, new CommitsThatCannotWrite(repository.Commits))
            .RunAsync(NewRun(repository.Path), 4, Brief);

        Assert.False(checkedResult.Succeeded);
        Assert.Null(checkedResult.CheckVerdict);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckWordsFileCannotBeWritten_FailsAndReturnsNoCheckVerdict()
    {
        // A Check that lost its words has no verdict, so a check that said FAIL does not send the
        // loop round; the step fails and the run stops.
        using var repository = await TempRepository.NewAsync();

        Directory.CreateDirectory(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c", "005-check-claude.md"));

        var checker = ScriptedAgent.Saying("FAIL\nReaderTests fails.");
        var checkedResult = await Runner(repository, checker).RunAsync(NewRun(repository.Path), 4, Brief);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.False(checkedResult.Succeeded);
        Assert.Null(checkedResult.CheckVerdict);
        Assert.StartsWith("Failed check", subject);
        Assert.Equal("failed", (await repository.TrailersOfHeadAsync())["Outcome"]);
        Assert.Contains(
            "Its words could not be written to its file, so no later step could read them.", checkedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckLeftNoWords_FailsWithoutAskingTheAgent()
    {
        // A fix after a check is told what the check found, so a check whose words were never
        // sealed leaves it nothing to go on. It fails without running, the way a fix after a
        // review that left no words does.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAReviewCheckThenEdit(repository.Path);

        var checkedRun = (await BeforeTheCheckFixAsync(repository, run, "FAIL\nReaderTests fails."))
            .WithStep(4, step => step with { Commit = null });

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        var fixedResult = await Runner(repository, fixer).RunAsync(checkedRun, 5, Brief);

        Assert.False(fixedResult.Succeeded);
        Assert.Empty(fixer.Prompts);
        Assert.Contains("The check this step answers left no words", fixedResult.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckGivesAVerdict_ReturnsIt()
    {
        // The Check loop fixes and checks again on a FAIL and nowhere else (ADR-008), so the
        // verdict travels back as a value rather than only as a word in the step's sentence.
        using var repository = await TempRepository.NewAsync();

        var passed = await Run(repository, ScriptedAgent.Saying("PASS\ndotnet test"), RunStepKind.Check);
        var failed = await Run(repository, ScriptedAgent.Saying("FAIL\nReaderTests fails."), RunStepKind.Check);

        Assert.Equal(CheckVerdict.Pass, passed.CheckVerdict);
        Assert.Equal(CheckVerdict.Fail, failed.CheckVerdict);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckGivesNoVerdict_ReturnsNone()
    {
        // A check with no verdict fails the run at once rather than going round: running it again
        // would not change anything.
        using var repository = await TempRepository.NewAsync();

        var result = await Run(repository, ScriptedAgent.Saying("I ran the build."), RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Null(result.CheckVerdict);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckAgentFailsAfterSayingFail_ReturnsNoVerdict()
    {
        // Only an agent that finished has a verdict. One that crashed or timed out after printing
        // FAIL fails the run outright; going round the loop would fix a failure nobody confirmed.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("FAIL\nReaderTests fails.", AgentOutcome.Failed);
        var result = await Run(repository, agent, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Null(result.CheckVerdict);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains("### 5. check — agent — failed", page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckFailsInWords_SaysWhatItSaid()
    {
        // A check may name the failure on the verdict line itself and then go on to the commands
        // and Verify items. That verdict line is the reason, and the sentence carries exactly one
        // period before the commit rather than the first command.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying(
            "FAIL: the build broke.\ndotnet build src/KnowledgeNetwork.sln\n" +
            "Left out: nothing\nVerify: not run — the build failed");
        var result = await Run(repository, checker, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("the build broke. Recorded as", result.Detail);
        Assert.DoesNotContain("dotnet build", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFailAndSkipsItemTwo_FallsBackToTheVerdictLine()
    {
        // A bare FAIL whose next line is item 3 has no line naming the failure, so the reply's first
        // line is the reason and a command is never shown as what failed.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying(
            "FAIL\n3. dotnet build src/KnowledgeNetwork.sln\nLeft out: nothing\n" +
            "Verify: not run — the build failed");
        var result = await Run(repository, checker, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("The check step failed: FAIL.", result.Detail);
        Assert.DoesNotContain("dotnet build", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFailedAndNamesItOnTheNextLine_SaysThatLine()
    {
        // The verdict is any line starting with FAIL, so the word may carry a tail of its own.
        // That tail is not the failure; the line naming it below is, and the board must not read
        // "ED" or a bare period as what went wrong.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying(
            "FAILED\nTwo tests in the reader suite broke.\n" +
            "Left out: nothing\nVerify: not run — the build failed");
        var result = await Run(repository, checker, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("Two tests in the reader suite broke.", result.Detail);
        Assert.DoesNotContain("FAIL", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFailPeriodAndNamesItOnTheNextLine_SaysThatLine()
    {
        // A verdict word ending on a period leaves a stray dot after FAIL. It names nothing, so the
        // line below is the reason and the sentence carries a word rather than a lone period.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying(
            "FAIL.\nTwo tests in the reader suite broke.\n" +
            "Left out: nothing\nVerify: not run — the build failed");
        var result = await Run(repository, checker, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("Two tests in the reader suite broke.", result.Detail);
        Assert.DoesNotContain("FAIL.", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFailThenACodeFence_FallsBackToTheVerdictLine()
    {
        // A bare FAIL that skips item 2 and wraps its commands in a fence leaves a next line with
        // no words in it. That names nothing, so the board reads the verdict rather than a lone
        // period.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying(
            "FAIL\n```\ndotnet build src/KnowledgeNetwork.sln\n```\n" +
            "Left out: nothing\nVerify: not run — the build failed");
        var result = await Run(repository, checker, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("The check step failed: FAIL.", result.Detail);
        Assert.DoesNotContain("failed: .", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckSaysFailThenADressedVerifyLine_FallsBackToTheVerdictLine()
    {
        // The Verify line is read the same dressed or plain, so a bare FAIL followed straight by
        // "**Verify**:" has no line naming the failure, and the Verify line is not shown as one.
        using var repository = await TempRepository.NewAsync();

        var checker = ScriptedAgent.Saying("FAIL\n**Verify**: not run — the build failed");
        var result = await Run(repository, checker, RunStepKind.Check);

        Assert.False(result.Succeeded);
        Assert.Contains("The check step failed: FAIL.", result.Detail);
        Assert.DoesNotContain("Verify**", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckWritesFiles_CommitsThemApartUnderTheCheck()
    {
        // A Check was told to read, not edit. Its own commit holds only its words file and the
        // record, and anything else it wrote is committed apart under the check's name (ADR-013 §5).
        using var repository = await TempRepository.NewAsync();
        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
        };

        var agent = ScriptedAgent.Editing("artifacts/report.txt", "generated", "PASS\ndotnet test");
        var result = await Runner(repository, agent).RunAsync(run, 2, Brief);

        Assert.True(result.Succeeded);
        Assert.Equal(["artifacts/report.txt"], result.FilesCommittedApart);

        var own = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD^"]);

        Assert.Contains(".kncode/runs/a3f21b9c.md", own.StandardOutput);
        Assert.Contains(".kncode/runs/a3f21b9c/003-check-claude.md", own.StandardOutput);
        Assert.DoesNotContain("artifacts/report.txt", own.StandardOutput);

        var apart = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        Assert.Contains("artifacts/report.txt", apart.StandardOutput);
        Assert.StartsWith("Files left by the check", (await repository.MessageOfHeadAsync()).Split('\n')[0]);
    }

    [NeedsGitFact]
    public async Task RunAsync_CheckChangesTheLockedList_CommitsItApartAndHoldsIt()
    {
        // The list sits in the tool's own folder, but it is not the run's bookkeeping: a Check that
        // edits it is held, as one that staged everything always was, and the commit apart carries
        // the edit its Held trailer names, so Allow keeps it and Drop restores it.
        using var repository = await TempOriginRepository.NewAsync("run/31-the-agent-steps-0badcafe");

        Directory.CreateDirectory(Path.Combine(repository.Directory, ".kncode"));
        await File.WriteAllTextAsync(
            Path.Combine(repository.Directory, LockedFiles.ListPath), "[locked]\nCLAUDE.md\n");
        await repository.Git.RunAsync(repository.Directory, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Directory, ["commit", "--message", "The list"]);

        var agent = ScriptedAgent.Editing(LockedFiles.ListPath, "[locked]\n", "PASS\ndotnet test");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithLockedFilesGuard(new LockedFilesGuard(repository.Git))
            .Build();

        var run = NewRun(repository.Directory) with
        {
            Branch = repository.Branch,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)),
        };
        var result = await runner.RunAsync(run, 2, Brief);

        Assert.True(result.Succeeded);
        Assert.Equal([LockedFiles.ListPath], result.Held);
        Assert.Equal([LockedFiles.ListPath], result.FilesCommittedApart);

        var apart = await repository.Git.RunAsync(
            repository.Directory, ["show", "--name-only", "--format=", "HEAD"]);

        Assert.Contains(LockedFiles.ListPath, apart.StandardOutput);
        Assert.False(
            await repository.OriginHasBranchAsync(repository.Branch),
            "a held change reached the remote before the person answered");
    }
}
