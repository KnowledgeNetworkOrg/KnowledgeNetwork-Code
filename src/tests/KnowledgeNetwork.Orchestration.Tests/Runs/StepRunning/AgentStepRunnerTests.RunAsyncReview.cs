using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.StepRunning;

public sealed partial class AgentStepRunnerTests
{
    [NeedsGitFact]
    public async Task RunAsync_ReviewGivesAVerdict_SucceedsWithItInTheDetail()
    {
        // A review that reached a verdict is a successful review whichever of the three it is: a
        // run is never stopped by a reviewer's opinion. Only a reply with no verdict fails the step.
        using var repository = await TempRepository.NewAsync();

        foreach (var (reply, recorded, _) in ReviewVerdicts)
        {
            var agent = ScriptedAgent.Saying($"{reply}\n\nMust fix: none.");
            var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
                .Build()
                .RunAsync(
                    RunBuilder.WithSteps(
                            StepBuilder.Prepare(),
                            StepBuilder.Plan(),
                            StepBuilder.Edit(),
                            StepBuilder.Review(),
                            StepBuilder.Check(),
                            StepBuilder.Land())
                        .InDirectory(repository.Path)
                        .OnBranch(RunBranch)
                        .Build(),
                    3,
                    Brief);

            result.Succeeded.ShouldBeTrue(reply);
            result.Detail.ShouldContain($"{recorded}.", Case.Sensitive);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewGivesAVerdict_ReturnsIt()
    {
        // The review loop goes round again on a REVISE and nowhere else (ADR-008), so the verdict
        // travels back as a value rather than only as a word in the step's sentence.
        using var repository = await TempRepository.NewAsync();

        foreach (var (reply, _, verdict) in ReviewVerdicts)
        {
            var agent = ScriptedAgent.Saying($"{reply}\n\nMust fix: none.");
            var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
                .Build()
                .RunAsync(
                    RunBuilder.WithSteps(
                            StepBuilder.Prepare(),
                            StepBuilder.Plan(),
                            StepBuilder.Edit(),
                            StepBuilder.Review(),
                            StepBuilder.Check(),
                            StepBuilder.Land())
                        .InDirectory(repository.Path)
                        .OnBranch(RunBranch)
                        .Build(),
                    3,
                    Brief);

            result.Verdict.ShouldBe(verdict);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewVerdictAfterAPreamble_SucceedsWithIt()
    {
        // The card's incident: a reviewer that opens with a sentence of chat then gives MINOR on a
        // line of its own has given a verdict, and reading only the first line failed the run and
        // closed the pull request over formatting (#217).
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying(
            "I've finished the checks. Nothing edits the shared empty notebook in place, so that's safe "
            + "and doesn't need a finding. Here is the review.\n\nMINOR\n\nMust fix: none.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunBuilder.WithSteps(
                        StepBuilder.Prepare(),
                        StepBuilder.Plan(),
                        StepBuilder.Edit(),
                        StepBuilder.Review(),
                        StepBuilder.Check(),
                        StepBuilder.Land())
                    .InDirectory(repository.Path)
                    .OnBranch(RunBranch)
                    .Build(),
                3,
                Brief);

        result.Succeeded.ShouldBeTrue();
        result.Verdict.ShouldBe(ReviewVerdict.Minor);
        result.Detail.ShouldContain("MINOR.", Case.Sensitive);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        subject.ShouldStartWith("Review #31", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewRaisesAFlag_ReturnsTheCategoryAndQuestion()
    {
        // A FLAG line on its own is read the way a verdict is: the category it named and the one
        // question it asked travel back so the coordinator can put them to the person.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.\n\nFLAG: scope: Does this change also touch the caller?");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunBuilder.WithSteps(
                        StepBuilder.Prepare(),
                        StepBuilder.Plan(),
                        StepBuilder.Edit(),
                        StepBuilder.Review(),
                        StepBuilder.Check(),
                        StepBuilder.Land())
                    .InDirectory(repository.Path)
                    .OnBranch(RunBranch)
                    .Build(),
                3,
                Brief);

        result.Flag.ShouldNotBeNull();
        result.Flag.Category.ShouldBe("scope");
        result.Flag.Question.ShouldBe("Does this change also touch the caller?");
    }

    [NeedsGitFact]
    public async Task RunAsync_FlagWithAnUnknownCategory_ReadsAmbiguous()
    {
        // The category list is fixed, and a name outside it is read as ambiguous rather than
        // inventing a new one — the question is kept.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2.\n\nFLAG: something-else: a question?");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunBuilder.WithSteps(
                        StepBuilder.Prepare(),
                        StepBuilder.Plan(),
                        StepBuilder.Edit(),
                        StepBuilder.Review(),
                        StepBuilder.Check(),
                        StepBuilder.Land())
                    .InDirectory(repository.Path)
                    .OnBranch(RunBranch)
                    .Build(),
                3,
                Brief);

        result.Flag.ShouldNotBeNull();
        result.Flag.Category.ShouldBe("ambiguous");
        result.Flag.Question.ShouldBe("a question?");
    }

    [NeedsGitFact]
    public async Task RunAsync_FlagSaysNone_ReturnsNoFlag()
    {
        // The flag is one item in a numbered list of what to reply with, and a reply that fills in
        // every item writes it even when nothing is stuck. Read as a flag, that would stop a
        // healthy loop to ask the person a question nobody asked.
        using var repository = await TempRepository.NewAsync();

        foreach (var line in new[] { "FLAG: none", "FLAG: None.", "4. FLAG: n/a", "**FLAG:** none", "FLAG:" })
        {
            var agent = ScriptedAgent.Saying($"PASS\n\nMust fix: none.\n\n{line}");
            var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
                .Build()
                .RunAsync(
                    RunBuilder.WithSteps(
                            StepBuilder.Prepare(),
                            StepBuilder.Plan(),
                            StepBuilder.Edit(),
                            StepBuilder.Review(),
                            StepBuilder.Check(),
                            StepBuilder.Land())
                        .InDirectory(repository.Path)
                        .OnBranch(RunBranch)
                        .Build(),
                    3,
                    Brief);

            result.Flag.ShouldBeNull();
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_FlagWrappedInMarkdown_ReturnsTheCategoryAndQuestion()
    {
        // A reply may number, bullet, bold or backtick the flag line. Those marks are not part of
        // the flag, and missing a real flag over them would send a stuck loop round again silently.
        using var repository = await TempRepository.NewAsync();

        var lines = new[]
        {
            "4. FLAG: scope: Should the caller change too?",
            "- FLAG: scope: Should the caller change too?",
            "**FLAG:** scope: Should the caller change too?",
            "`FLAG: scope: Should the caller change too?`",
        };

        foreach (var line in lines)
        {
            var agent = ScriptedAgent.Saying($"REVISE\n\nMust fix:\n1. src/Reader.cs:2.\n\n{line}");
            var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
                .Build()
                .RunAsync(
                    RunBuilder.WithSteps(
                            StepBuilder.Prepare(),
                            StepBuilder.Plan(),
                            StepBuilder.Edit(),
                            StepBuilder.Review(),
                            StepBuilder.Check(),
                            StepBuilder.Land())
                        .InDirectory(repository.Path)
                        .OnBranch(RunBranch)
                        .Build(),
                    3,
                    Brief);

            result.Flag.ShouldNotBeNull();
            result.Flag.Category.ShouldBe("scope");
            result.Flag.Question.ShouldBe("Should the caller change too?");
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewMarksAFindingAgain_ReadsNoProgress()
    {
        // A repeat review that marks a Must fix finding with `(again)` is reporting no progress, not
        // a fresh finding: another round would not change it.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer. (again)");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunWithALoop(repository.Path, null, (RunStepOrigin.ReviewLoop, 0), (RunStepOrigin.ReviewLoop, 1)),
                5,
                Brief);

        result.HadNoProgress.ShouldBeTrue();
    }

    [NeedsGitFact]
    public async Task RunAsync_FirstReviewMarksAFindingAgain_ReadsNoProgressFalse()
    {
        // A run's first review has no earlier finding to repeat, so an (again) mark means nothing;
        // reading it as no progress would pause a run that never went round.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer. (again)");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunBuilder.WithSteps(
                        StepBuilder.Prepare(),
                        StepBuilder.Plan(),
                        StepBuilder.Edit(),
                        StepBuilder.Review(),
                        StepBuilder.Check(),
                        StepBuilder.Land())
                    .InDirectory(repository.Path)
                    .OnBranch(RunBranch)
                    .Build(),
                3,
                Brief);

        result.Succeeded.ShouldBeTrue();
        result.HadNoProgress.ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewMarksAFindingAgainUnderADecoratedHeading_ReadsNoProgress()
    {
        // A reply may bold or head its Must fix list, and the mark still sits on a finding: the
        // heading is read through the same decoration-stripping as a verdict.
        using var repository = await TempRepository.NewAsync();

        foreach (var heading in new[] { "**Must fix:**", "## Must fix:" })
        {
            var agent = ScriptedAgent.Saying($"REVISE\n\n{heading}\n1. src/Reader.cs:2 does not buffer. (again)");
            var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
                .Build()
                .RunAsync(
                    RunWithALoop(repository.Path, null, (RunStepOrigin.ReviewLoop, 0), (RunStepOrigin.ReviewLoop, 1)),
                    5,
                    Brief);

            result.HadNoProgress.ShouldBeTrue(result.Detail);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_AgainMarkOutsideTheMustFixList_ReadsNoProgressFalse()
    {
        // The `(again)` mark only means anything on a Must fix finding. One in the Optional list, an
        // assumption or a scope note is the reviewer's own phrasing, not a signal the loop stalled,
        // and a passing review carrying one must not make the loop ask as though nothing had changed.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying(
            "MINOR\n\nMust fix: none.\n\nOptional:\n1. Consider buffering the reader (again).");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunWithALoop(repository.Path, null, (RunStepOrigin.ReviewLoop, 0), (RunStepOrigin.ReviewLoop, 1)),
                5,
                Brief);

        result.HadNoProgress.ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task RunAsync_AgainInAssumptionsWithNoOptional_DoesNotStopForNoProgress()
    {
        // The `(again)` mark counts only on a Must fix finding. With no Optional line, an earlier
        // reading ran on into the Assumptions and stopped the loop over a guess the reviewer wrote.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.\n\n"
            + "Assumptions: the cache is shared (again).");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunWithALoop(repository.Path, null, (RunStepOrigin.ReviewLoop, 0), (RunStepOrigin.ReviewLoop, 1)),
                5,
                Brief);

        result.HadNoProgress.ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task RunAsync_AgainUnderBoldMustFixWithoutColon_StopsForNoProgress()
    {
        // A bold Must fix heading without its colon still opens the findings, so a real `(again)`
        // under it is read and the loop stops as it should.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying(
            "REVISE\n\n**Must fix**\n1. src/Reader.cs:2 does not buffer. (again)");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunWithALoop(repository.Path, null, (RunStepOrigin.ReviewLoop, 0), (RunStepOrigin.ReviewLoop, 1)),
                5,
                Brief);

        result.HadNoProgress.ShouldBeTrue(result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewGivesNoVerdict_Fails()
    {
        // An agent that ignored the one instruction about its reply has not reviewed anything, and
        // reading its thoughts as a pass is how a gap reaches a pull request. The sentence says the
        // reviewer answered and its answer could not be read, not that it stayed silent (#217).
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("I had a look around the repository and it seems fine.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunBuilder.WithSteps(
                        StepBuilder.Prepare(),
                        StepBuilder.Plan(),
                        StepBuilder.Edit(),
                        StepBuilder.Review(),
                        StepBuilder.Check(),
                        StepBuilder.Land())
                    .InDirectory(repository.Path)
                    .OnBranch(RunBranch)
                    .Build(),
                3,
                Brief);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("the reviewer answered, but the tool could not read a verdict from its answer", Case.Sensitive);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        subject.ShouldStartWith("Failed review #31", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewSaysNothing_FailsSayingSo()
    {
        // A reviewer that gave no answer must not be described as one whose answer could not be read.
        using var repository = await TempRepository.NewAsync();

        var result = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("")),
                repository.Commits)
            .Build()
            .RunAsync(
                RunBuilder.WithSteps(
                        StepBuilder.Prepare(),
                        StepBuilder.Plan(),
                        StepBuilder.Edit(),
                        StepBuilder.Review(),
                        StepBuilder.Check(),
                        StepBuilder.Land())
                    .InDirectory(repository.Path)
                    .OnBranch(RunBranch)
                    .Build(),
                3,
                Brief);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("the reviewer said nothing", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewGivesNoVerdict_RecordCarriesTheReason()
    {
        // A failed step has no later commit to fill its sentence in, so the record written before its
        // own commit has to carry the reason rather than showing "failed" and nothing more (#217).
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("I had a look around the repository and it seems fine.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunBuilder.WithSteps(
                        StepBuilder.Prepare(),
                        StepBuilder.Plan(),
                        StepBuilder.Edit(),
                        StepBuilder.Review(),
                        StepBuilder.Check(),
                        StepBuilder.Land())
                    .InDirectory(repository.Path)
                    .OnBranch(RunBranch)
                    .Build(),
                3,
                Brief);

        result.Succeeded.ShouldBeFalse();

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        page.StandardOutput.ShouldContain("The review step failed: the reviewer answered, but the tool could not read a verdict"
            + " from its answer.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewSucceeds_CommitsSubjectReview()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunBuilder.WithSteps(
                        StepBuilder.Prepare(),
                        StepBuilder.Plan(),
                        StepBuilder.Edit(),
                        StepBuilder.Review(),
                        StepBuilder.Check(),
                        StepBuilder.Land())
                    .InDirectory(repository.Path)
                    .OnBranch(RunBranch)
                    .Build(),
                3,
                Brief);

        result.Succeeded.ShouldBeTrue();

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        subject.ShouldStartWith("Review #31", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWritesFiles_CommitsThemApartWithTheStepsTrailers()
    {
        // The reviewer was told to report and never to edit. Anything it wrote anyway is the step's
        // doing, so it rides in a commit of its own right after the review's, under the step's name,
        // rather than being absorbed by the next step's commit (ADR-013 §5).
        using var repository = await TempRepository.NewAsync();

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
        var agent = ScriptedAgent.Editing(
            "notes.md", "the reviewer should not have written this", "PASS\n\nMust fix: none.");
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
                new TestAgentRegistry(ScriptedAgent.Saying("PASS\ndotnet test")),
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
            .RunAsync(
                RunBuilder.WithSteps(
                        StepBuilder.Prepare(),
                        StepBuilder.Plan(),
                        StepBuilder.Edit(),
                        StepBuilder.Review(),
                        StepBuilder.Check(),
                        StepBuilder.Land())
                    .InDirectory(repository.Path)
                    .OnBranch(RunBranch)
                    .Build(),
                3,
                Brief);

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
        // no stray file to commit apart.
        using var repository = await TempRepository.NewAsync();

        var before = await repository.CommitCountAsync();
        var result = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Saying("PASS\n\nMust fix: none.")),
                repository.Commits)
            .Build()
            .RunAsync(
                RunBuilder.WithSteps(
                        StepBuilder.Prepare(),
                        StepBuilder.Plan(),
                        StepBuilder.Edit(),
                        StepBuilder.Review(),
                        StepBuilder.Check(),
                        StepBuilder.Land())
                    .InDirectory(repository.Path)
                    .OnBranch(RunBranch)
                    .Build(),
                3,
                Brief);

        result.Succeeded.ShouldBeTrue();
        result.FilesCommittedApart.ShouldBeEmpty();
        (await repository.CommitCountAsync()).ShouldBe(before + 1);
        (await repository.MessageOfHeadAsync()).Split('\n')[0].ShouldStartWith("Review #31", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewChangesALockedFile_HoldsItInTheCommitApartAndDoesNotPush()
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

        var agent = ScriptedAgent.Editing(
            "CLAUDE.md", "rules, rewritten by the review\n", "PASS\n\nMust fix: none.");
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
        (await repository.OriginHasBranchAsync(repository.Branch)).ShouldBeFalse("a held change reached the remote before the person answered");
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithAPlan_SendsThePlansText()
    {
        // The plan is the card restated at the front of the run, and the reviewer judges the change
        // against it. It is read back out of the plan step's commit rather than held in memory, so
        // a run restarted between the plan and the review still has it.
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

        var planner = ScriptedAgent.Saying("1. Only the reader.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        planned.Succeeded.ShouldBeTrue();

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var reviewed = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run.Succeeded(1, planned.Detail).Recording(1, planned.Commit, planned.SessionId), 3, Brief);

        reviewed.Succeeded.ShouldBeTrue();

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("1. Only the reader.", Case.Sensitive);
        prompt.ShouldContain("<plan>", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithoutAPlan_SaysThereWasNone()
    {
        // A Review placed before any Plan step still runs. It is told no plan was recorded and no
        // words came from the step before it, rather than handed empty tags to interpret.
        using var repository = await TempRepository.NewAsync();

        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var agent = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunBuilder.WithSteps(
                        StepBuilder.Prepare(),
                        StepBuilder.Plan(),
                        StepBuilder.Edit(),
                        StepBuilder.Review(),
                        StepBuilder.Check(),
                        StepBuilder.Land())
                    .InDirectory(repository.Path)
                    .OnBranch(RunBranch)
                    .CutFrom("main", baseCommit)
                    .Build(),
                3,
                Brief);

        result.Succeeded.ShouldBeTrue();

        var prompt = agent.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("(No plan was recorded for this run.)", Case.Sensitive);
        prompt.ShouldContain("(No words from the step before this one.)", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithOnlyAnOlderPlan_SaysThereWasNone()
    {
        // The plan lookup walks back no further than the most recent Plan step, whether or not it
        // left a file: an older plan is not this run's plan, and its words would be presented as
        // though it were. The plan step that ran and left no commit is the case this pins.
        using var repository = await TempRepository.NewAsync();

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Plan(),
                StepBuilder.Review(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var first = ScriptedAgent.Saying("1. Only the reader.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(first), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        planned.Succeeded.ShouldBeTrue();

        // The premise: the first plan really left words behind, so their absence below is the
        // lookup's doing rather than an empty file's.
        planned.Commit.ShouldNotBeNull();

        // A second plan step ran and succeeded, but its commit could not be written.
        var afterSecondPlan = run
            .Succeeded(1, planned.Detail)
            .Recording(1, planned.Commit, planned.SessionId)
            .Succeeded(2, "Read the card and wrote a plan in 9s.");

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var reviewed = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(afterSecondPlan, 3, Brief);

        reviewed.Succeeded.ShouldBeTrue();

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldNotContain("1. Only the reader.", Case.Sensitive);
        prompt.ShouldContain("(No plan was recorded for this run.)", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithAChange_SendsTheDiffFromTheRunsStart()
    {
        // The change is what the reviewer judges, so it is handed the diff from the commit the run
        // started on. The run's own record is left out, because that is the tool's bookkeeping and
        // not work the run did.
        using var repository = await TempRepository.NewAsync();

        var baseCommit = await repository.Commits.HeadAsync(repository.Path);

        await repository.WriteAsync("src/Reader.cs", "one\ntwo\n");
        await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #31",
            StageEverything = true,
        });

        var agent = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(
                RunBuilder.WithSteps(
                        StepBuilder.Prepare(),
                        StepBuilder.Plan(),
                        StepBuilder.Edit(),
                        StepBuilder.Review(),
                        StepBuilder.Check(),
                        StepBuilder.Land())
                    .InDirectory(repository.Path)
                    .OnBranch(RunBranch)
                    .CutFrom("main", baseCommit)
                    .Build(),
                3,
                Brief);

        result.Succeeded.ShouldBeTrue();

        var prompt = agent.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("src/Reader.cs", Case.Sensitive);
        prompt.ShouldContain("+two", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewCommitCannotBeWritten_Fails()
    {
        // A Review's entire product is its words, and they travel in the commit it writes. A commit
        // that could not be written leaves the next step nothing to read, so the Review fails
        // itself, and an ordinary retry re-runs this step rather than the Fix after it.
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

        var reviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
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

        var reviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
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
    public async Task RunAsync_ReviewLeftNoWords_FailsWithoutAskingTheAgent()
    {
        // Since #196 a Review that loses its words fails itself, so a Fix after it is only reached
        // on a run built by hand to reach the guard. The step must not be sent a placeholder and
        // then excuse an empty result: it fails without running, and the run stops with a sentence
        // saying why.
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

        // A review with no commit, and so no file for the fix to read: what a run stored before
        // #196 could leave behind.
        before = before.WithStep(3, step => step with { Commit = null });

        var fixer = ScriptedAgent.Saying("Nothing to fix.");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(before, 4, Brief);

        fixedResult.Succeeded.ShouldBeFalse();
        fixer.Prompts.ShouldBeEmpty();
        fixedResult.Detail.ShouldContain("left no words", Case.Sensitive);
    }
}
