using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncReviewTests : AgentStepRunnerTestsBase
{
    [Fact]
    public async Task RunAsync_ReviewGivesAVerdict_ReturnsIt()
    {
        // The review loop goes round again on a REVISE and nowhere else (ADR-008), so the verdict
        // travels back as a value rather than only as a word in the step's sentence.
        using var repository = new SeededRepository();

        foreach (var (press, _, verdict) in ReviewVerdicts)
        {
            var agent = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, press, "Must fix: none.");
            var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
                .Build()
                .RunAsync(AllKinds(repository), 3, Brief);

            result.Verdict.ShouldBe(verdict);
        }
    }

    [Fact]
    public async Task RunAsync_ReviewRaisesAFlag_ReturnsTheCategoryAndQuestion()
    {
        // A FLAG line on its own is read off the reply as before: the category it named and the one
        // question it asked travel back so the coordinator can put them to the person. The wordings
        // a flag may arrive in, and the ones that say there is none, are ReplyJudgeTests' rows.
        using var repository = new SeededRepository();

        var agent = ScriptedAgent.Reviewing(
            AgentStepRunnerBuilder.Buttons,
            "REVISE",
            "Must fix:\n1. src/Reader.cs:2 does not buffer.\n\nFLAG: scope: Does this change also touch the caller?");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(AllKinds(repository), 3, Brief);

        result.Flag.ShouldNotBeNull();
        result.Flag.Category.ShouldBe("scope");
        result.Flag.Question.ShouldBe("Does this change also touch the caller?");
    }

    [Fact]
    public async Task RunAsync_ReviewGivesNoVerdict_RecordCarriesTheReason()
    {
        // A failed step has no later commit to fill its sentence in, so the record written before its
        // own commit has to carry the reason rather than showing "failed" and nothing more.
        using var repository = new SeededRepository();

        var run = AllKinds(repository);
        var agent = ScriptedAgent.Reviewing(
            AgentStepRunnerBuilder.Buttons, null, "PASS\n\nI had a look around the repository and it seems fine.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, 3, Brief);

        result.Succeeded.ShouldBeFalse();

        var page = await repository.Commits.FileAsync(repository.Path, result.Commit!, Record.PathOf(run));

        page.ShouldContain(
            "The review step failed: the reviewer finished without giving a verdict.", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_ReviewPressedThenTimedOut_Fails()
    {
        // A press counts only when the agent finished: one that timed out after pressing has not
        // finished reviewing, so the step still fails (ADR-010 §4).
        using var repository = new SeededRepository();

        var agent = ScriptedAgent.Reviewing(
            AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:2.", AgentOutcome.TimedOut);
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(AllKinds(repository), 3, Brief);

        result.Succeeded.ShouldBeFalse();
        result.Verdict.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_ReviewWithoutButtons_DoesNotRunTheAgent()
    {
        // Serving the button is a condition of running the review: without a server the reviewer
        // would be told to press a button whose press nobody reads.
        using var repository = new SeededRepository();

        var agent = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithoutButtons()
            .Build()
            .RunAsync(AllKinds(repository), 3, Brief);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("The review's verdict button could not be offered, so the review did not run.", Case.Sensitive);
        agent.Prompts.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_ReviewBeforeTheEngineAddressIsKnown_DoesNotRunTheAgent()
    {
        using var repository = new SeededRepository();

        var agent = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithButtons(new ButtonServer(NullLogger<ButtonServer>.Instance))
            .Build()
            .RunAsync(AllKinds(repository), 3, Brief);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("The review's verdict button could not be offered, so the review did not run.", Case.Sensitive);
        agent.Prompts.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_ReviewFinished_ClosesItsButtons()
    {
        // The address is private to the step and stops answering the moment the step ends, so a
        // press can never be recorded against a review that has already been judged.
        using var repository = new SeededRepository();

        var server = new ButtonServer(NullLogger<ButtonServer>.Instance) { EngineAddress = "http://127.0.0.1:9" };
        string? address = null;

        var agent = new ScriptedAgent(request =>
        {
            address = request.ButtonsAddress;
            ScriptedAgent.Press(server, request, "PASS");

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "Must fix: none.", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        });

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithButtons(server)
            .Build()
            .RunAsync(AllKinds(repository), 3, Brief);

        result.Succeeded.ShouldBeTrue();

        var token = address!.Split('/')[^2];

        server.Answer(token, """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"submit_verdict","arguments":{"verdict":"REVISE"}}}""")
            .Status.ShouldBe(404);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWritesFiles_CommitsThemApartWithTheStepsTrailers()
    {
        // The reviewer was told to report and never to edit. Anything it wrote anyway is the step's
        // doing, so it rides in a commit of its own right after the review's, under the step's name,
        // rather than being absorbed by the next step's commit (ADR-013 §5).
        using var repository = await TempRepository.NewAsync();

        var run = AllKinds(repository);
        var agent = ScriptedAgent.ReviewingAndEditing(
            AgentStepRunnerBuilder.Buttons, "notes.md", "the reviewer should not have written this", "PASS", "Must fix: none.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, 3, Brief);

        result.Succeeded.ShouldBeTrue();
        result.FilesCommittedApart.ShouldBe(["notes.md"]);
        result.Commit.ShouldBe(await repository.Commits.HeadAsync(repository.Path));

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        subject.ShouldStartWith("Files left by the review", Case.Sensitive);

        var trailers = await repository.TrailersOfHeadAsync();

        trailers["Step"].ShouldBe("review");
        trailers["Outcome"].ShouldBe("succeeded");

        // The review's own commit is the apart commit's parent, and it does not carry the stray file.
        var own = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD^"]);

        own.StandardOutput.ShouldNotContain("notes.md", Case.Sensitive);
        own.StandardOutput.ShouldContain(".kncode/runs/a3f21b9c/004-review-claude.md", Case.Sensitive);

        // The next step commits against the apart commit and so does not carry the stray file either.
        var afterReview = run
            .Succeeded(3, result.Detail)
            .Recording(3, result.Commit, result.SessionId, result.RanWith, filesCommittedApart: result.FilesCommittedApart);

        var checkedResult = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Checking(AgentStepRunnerBuilder.Buttons, "PASS", "dotnet test")),
                repository.Commits)
            .Build()
            .RunAsync(afterReview, 4, Brief);

        checkedResult.Succeeded.ShouldBeTrue();

        var next = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        next.StandardOutput.ShouldNotContain("notes.md", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewDoesNotFinish_CommitsItsFilesApartToo()
    {
        // The same rule on the failure path: a review that never gave a verdict still left the file
        // it wrote, and that file is committed apart under the review's own name rather than kept
        // out of the history.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Editing(
            "notes.md", "the reviewer should not have written this", "PASS", AgentOutcome.Failed);
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(AllKinds(repository), 3, Brief);

        result.Succeeded.ShouldBeFalse();
        result.FilesCommittedApart.ShouldBe(["notes.md"]);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        subject.ShouldStartWith("Files left by the review", Case.Sensitive);
        (await repository.TrailersOfHeadAsync())["Outcome"].ShouldBe("failed");
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewChangesNothing_MakesOneCommit()
    {
        // A review that leaves nothing behind makes its own single commit, as it always has: there is
        // no stray file to commit apart. Its subject says Review, which is the runner handing the
        // step's kind to Subject; the other subjects are AgentStepRunnerTests.Rules' rows.
        using var repository = await TempRepository.NewAsync();

        var before = await repository.CommitCountAsync();
        var agent = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(AllKinds(repository), 3, Brief);

        result.Succeeded.ShouldBeTrue();
        result.FilesCommittedApart.ShouldBeEmpty();
        (await repository.CommitCountAsync()).ShouldBe(before + 1);
        (await repository.MessageOfHeadAsync()).Split('\n')[0].ShouldStartWith("Review #31", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewChangesALockedFile_HoldsItInTheCommitApartAndPushes()
    {
        // A review's stray change to a locked file is held for the person exactly as an edit's is,
        // but it rides in the commit apart: that commit is the step's recorded commit, so a Drop at
        // the decision after the review reads the held file back from it (ADR-013 §5).
        using var repository = await TempOriginRepository.NewAsync(RunBranch);

        Directory.CreateDirectory(Path.Combine(repository.Directory, ".kncode"));
        await File.WriteAllTextAsync(
            Path.Combine(repository.Directory, LockedFiles.ListPath), "[locked]\nCLAUDE.md\n");
        await File.WriteAllTextAsync(Path.Combine(repository.Directory, "CLAUDE.md"), "rules\n");
        await repository.Git.RunAsync(repository.Directory, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Directory, ["commit", "--message", "The list"]);

        var agent = ScriptedAgent.ReviewingAndEditing(
            AgentStepRunnerBuilder.Buttons, "CLAUDE.md", "rules, rewritten by the review\n", "PASS", "Must fix: none.");
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .WithLockedFilesGuard(new LockedFilesGuard(repository.Git))
            .Build();

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Directory)
            .OnBranch(repository.Branch)
            .Build();
        var result = await runner.RunAsync(run, 3, Brief);

        result.Succeeded.ShouldBeTrue();
        result.Held.ShouldBe(["CLAUDE.md"]);
        result.FilesCommittedApart.ShouldBe(["CLAUDE.md"]);
        result.Commit.ShouldBe(await repository.Commits.HeadAsync(repository.Directory));

        var trailers = await repository.Git.RunAsync(
            repository.Directory, ["log", "-1", "--format=%(trailers:key=Held,valueonly)"]);

        trailers.StandardOutput.Trim().ShouldBe("CLAUDE.md");
        (await repository.OriginHasBranchAsync(repository.Branch)).ShouldBeTrue("the held change apart never reached the remote");
    }

    [Fact]
    public async Task RunAsync_ReviewCommitCannotBeWritten_Fails()
    {
        // A Review's entire product is its words, and they travel in the commit it writes. A commit
        // that could not be written leaves the next step nothing to read, so the Review fails
        // itself, and an ordinary retry re-runs this step rather than the Fix after it.
        using var repository = new SeededRepository();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(reviewer),
                new CommitsThatCannotWrite(repository.Commits))
            .Build()
            .RunAsync(run, 3, Brief);

        reviewed.Succeeded.ShouldBeFalse();
        reviewed.Commit.ShouldBeNull();
        reviewed.Verdict.ShouldBeNull();
        reviewed.Detail.ShouldContain("Its words could not be sealed by a commit, so no later step could read them.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWordsFileCannotBeWritten_FailsAndCommitsAsFailed()
    {
        // Losing the words file leaves the next step nothing to read just as a lost commit does, so
        // the Review fails. Its commit is still written, and says so, so the branch and the store
        // agree.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        Directory.CreateDirectory(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c", "004-review-claude.md"));

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 3, Brief);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        reviewed.Succeeded.ShouldBeFalse();
        reviewed.Commit.ShouldNotBeNull();
        subject.ShouldStartWith("Failed review", Case.Sensitive);
        (await repository.TrailersOfHeadAsync())["Outcome"].ShouldBe("failed");
        reviewed.Detail.ShouldContain("Its words could not be written to its file, so no later step could read them.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task CommitRoundApartAsync_FilesLeftByTheRound_CommitsAndPushesThemApartOnce()
    {
        // The round's stray files are one commit of its own, made after both word files and pushed
        // like any other step's commit (ADR-013 §5).
        using var repository = await TempOriginRepository.NewAsync(RunBranch);

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
                StepBuilder.Land())
            .InDirectory(repository.Directory)
            .OnBranch(repository.Branch)
            .CutFrom("main", repository.BaseCommit)
            .Build()
            .Succeeded(3, "Reviewed the change: PASS.")
            .Failed(4, "The second reviewer failed.");

        await repository.WriteAsync("notes.md", "the reviewer should not have written this\n");

        var stepBase = await repository.Commits.HeadAsync(repository.Directory);
        var runner = new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("")), repository.Commits)
            .Build();

        var leftovers = await runner.CommitRoundApartAsync(
            run, 4, run.Steps[4], stepBase, repository.Directory, Brief, "claude", CancellationToken.None);

        leftovers.ShouldNotBeNull();
        leftovers.Files.ShouldBe(["notes.md"]);
        (await repository.MessageOfHeadAsync()).Split('\n')[0]
            .ShouldStartWith("Files left by the reviewers", Case.Sensitive);
        var outcome = await repository.Git.RunAsync(
            repository.Directory, ["log", "-1", "--format=%(trailers:key=Outcome,valueonly)"]);

        outcome.StandardOutput.Trim().ShouldBe("failed");
        (await repository.OriginHasBranchAsync(repository.Branch))
            .ShouldBeTrue("the round's commit apart never reached the remote");
    }

    [Fact]
    public async Task RunAsync_ReviewLeftNoWords_FailsWithoutAskingTheAgent()
    {
        // Since #196 a Review that loses its words fails itself, so a Fix after it is only reached
        // on a run built by hand to reach the guard. The step must not be sent a placeholder and
        // then excuse an empty result: it fails without running, and the run stops with a sentence
        // saying why.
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

        var planned = await repository.Commits.SealWordsAsync(run, 1, "1. Buffer the reads.\nAssumptions: none");
        run = run.Succeeded(1, "Wrote a plan.").Recording(1, planned, sessionId: null);

        var edited = await repository.Commits.SealWordsAsync(run, 2, "Done.");
        run = run.Succeeded(2, "Made the change.").Recording(2, edited, sessionId: null);

        // The review's words are written, as a real review's are; what the run stored names no
        // commit for them, which is what a run stored before #196 could leave behind. The fix must
        // not find them anywhere else either.
        _ = await repository.Commits.SealWordsAsync(run, 3, "Must fix: none.");
        run = run.Succeeded(3, "Reviewed the change.");

        var fixer = ScriptedAgent.Saying("Nothing to fix.");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(run, 4, Brief);

        fixedResult.Succeeded.ShouldBeFalse();
        fixer.Prompts.ShouldBeEmpty();
        fixedResult.Detail.ShouldContain("left no words", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_ReviewPressesFindings_HandsThemBack()
    {
        using var repository = new SeededRepository();

        var agent = ScriptedAgent.Pressing(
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

        var run = RunBuilder.WithSteps(StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, 0, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);
        result.Findings.ShouldNotBeNull();
        result.Findings!.Reports.ShouldHaveSingleItem().Bucket.ShouldBe(FindingBucket.MustFix);
    }

    [Fact]
    public async Task RunAsync_ReviewPressedFindingsThenTimedOut_HandsBackNone()
    {
        using var repository = new SeededRepository();

        var agent = ScriptedAgent.Pressing(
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
            "Must fix:\n1. src/Reader.cs:2 does not buffer.",
            AgentOutcome.TimedOut);

        var run = RunBuilder.WithSteps(StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, 0, Brief);

        result.Succeeded.ShouldBeFalse();
        result.Findings.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_ReviewPressesFindings_CommitsThemNumberedInItsWordsFile()
    {
        using var repository = new SeededRepository();

        var agent = ScriptedAgent.Pressing(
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

        var run = RunBuilder.WithSteps(StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, 0, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);

        var file = await repository.Commits.FileAsync(
            repository.Path,
            result.Commit!,
            StepFiles.PathOf(run, run.Steps[0].Id, run.Steps[0] with { RanWith = result.RanWith }));

        file.ShouldContain(StepFiles.FindingsStart, Case.Sensitive);
        file.ShouldContain("\"id\":\"R1-1\"", Case.Sensitive);
        file.ShouldContain("\"bucket\":\"MustFix\"", Case.Sensitive);
        StepFiles.WithoutFindings(file).ShouldBe("Must fix:\n1. src/Reader.cs:2 does not buffer.");
    }

    [Fact]
    public async Task RunAsync_ReviewFinishesWithoutAVerdict_CommitsNoFindings()
    {
        // Its presses do not count, so its file must not carry IDs its Retry would give again.
        using var repository = new SeededRepository();

        var agent = ScriptedAgent.Pressing(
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
            ],
            "Must fix:\n1. src/Reader.cs:2 does not buffer.");

        var run = RunBuilder.WithSteps(StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, 0, Brief);

        result.Succeeded.ShouldBeFalse();
        result.Findings.ShouldBeNull();

        var file = await repository.Commits.FileAsync(
            repository.Path,
            result.Commit!,
            StepFiles.PathOf(run, run.Steps[0].Id, run.Steps[0] with { RanWith = result.RanWith }));

        file.ShouldNotContain(StepFiles.FindingsStart, Case.Sensitive);
    }
}
