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
    public async Task RunAsync_ReviewGivesAVerdict_SucceedsWithItInTheDetail()
    {
        // A review that reached a verdict is a successful review whichever of the three it is: a
        // run is never stopped by a reviewer's opinion. Only a reply with no verdict fails the step.
        using var repository = await TempRepository.NewAsync();

        foreach (var (reply, recorded, _) in ReviewVerdicts)
        {
            var agent = ScriptedAgent.Saying($"{reply}\n\nMust fix: none.");
            var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

            Assert.True(result.Succeeded, reply);
            Assert.Contains($"{recorded}.", result.Detail);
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
            var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

            Assert.Equal(verdict, result.Verdict);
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
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.True(result.Succeeded);
        Assert.Equal(ReviewVerdict.Minor, result.Verdict);
        Assert.Contains("MINOR.", result.Detail);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.StartsWith("Review #31", subject);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewRaisesAFlag_ReturnsTheCategoryAndQuestion()
    {
        // A FLAG line on its own is read the way a verdict is: the category it named and the one
        // question it asked travel back so the coordinator can put them to the person.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.\n\nFLAG: scope: Does this change also touch the caller?");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.NotNull(result.Flag);
        Assert.Equal("scope", result.Flag.Category);
        Assert.Equal("Does this change also touch the caller?", result.Flag.Question);
    }

    [NeedsGitFact]
    public async Task RunAsync_FlagWithAnUnknownCategory_ReadsAmbiguous()
    {
        // The category list is fixed, and a name outside it is read as ambiguous rather than
        // inventing a new one — the question is kept.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2.\n\nFLAG: something-else: a question?");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.NotNull(result.Flag);
        Assert.Equal("ambiguous", result.Flag.Category);
        Assert.Equal("a question?", result.Flag.Question);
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
            var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

            Assert.Null(result.Flag);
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
            var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

            Assert.NotNull(result.Flag);
            Assert.Equal("scope", result.Flag.Category);
            Assert.Equal("Should the caller change too?", result.Flag.Question);
        }
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewMarksAFindingAgain_ReadsNoProgress()
    {
        // A repeat review that marks a Must fix finding with `(again)` is reporting no progress, not
        // a fresh finding: another round would not change it.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer. (again)");
        var result = await Runner(repository, agent).RunAsync(
            RunWithALoop(
                repository.Path,
                null,
                (RunStepOrigin.ReviewLoop, 0),
                (RunStepOrigin.ReviewLoop, 1)),
            5,
            Brief);

        Assert.True(result.HadNoProgress);
    }

    [NeedsGitFact]
    public async Task RunAsync_FirstReviewMarksAFindingAgain_ReadsNoProgressFalse()
    {
        // A run's first review has no earlier finding to repeat, so an (again) mark means nothing;
        // reading it as no progress would pause a run that never went round.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer. (again)");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.True(result.Succeeded);
        Assert.False(result.HadNoProgress);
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
            var result = await Runner(repository, agent).RunAsync(
                RunWithALoop(
                    repository.Path,
                    null,
                    (RunStepOrigin.ReviewLoop, 0),
                    (RunStepOrigin.ReviewLoop, 1)),
                5,
                Brief);

            Assert.True(result.HadNoProgress, result.Detail);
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
        var result = await Runner(repository, agent).RunAsync(
            RunWithALoop(
                repository.Path,
                null,
                (RunStepOrigin.ReviewLoop, 0),
                (RunStepOrigin.ReviewLoop, 1)),
            5,
            Brief);

        Assert.False(result.HadNoProgress);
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
        var result = await Runner(repository, agent).RunAsync(
            RunWithALoop(
                repository.Path,
                null,
                (RunStepOrigin.ReviewLoop, 0),
                (RunStepOrigin.ReviewLoop, 1)),
            5,
            Brief);

        Assert.False(result.HadNoProgress);
    }

    [NeedsGitFact]
    public async Task RunAsync_AgainUnderBoldMustFixWithoutColon_StopsForNoProgress()
    {
        // A bold Must fix heading without its colon still opens the findings, so a real `(again)`
        // under it is read and the loop stops as it should.
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying(
            "REVISE\n\n**Must fix**\n1. src/Reader.cs:2 does not buffer. (again)");
        var result = await Runner(repository, agent).RunAsync(
            RunWithALoop(
                repository.Path,
                null,
                (RunStepOrigin.ReviewLoop, 0),
                (RunStepOrigin.ReviewLoop, 1)),
            5,
            Brief);

        Assert.True(result.HadNoProgress, result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewGivesNoVerdict_Fails()
    {
        // An agent that ignored the one instruction about its reply has not reviewed anything, and
        // reading its thoughts as a pass is how a gap reaches a pull request. The sentence says the
        // reviewer answered and its answer could not be read, not that it stayed silent (#217).
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("I had a look around the repository and it seems fine.");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.False(result.Succeeded);
        Assert.Contains(
            "the reviewer answered, but the tool could not read a verdict from its answer", result.Detail);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.StartsWith("Failed review #31", subject);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewSaysNothing_FailsSayingSo()
    {
        // A reviewer that gave no answer must not be described as one whose answer could not be read.
        using var repository = await TempRepository.NewAsync();

        var result = await Runner(repository, ScriptedAgent.Saying(""))
            .RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.False(result.Succeeded);
        Assert.Contains("the reviewer said nothing", result.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewGivesNoVerdict_RecordCarriesTheReason()
    {
        // A failed step has no later commit to fill its sentence in, so the record written before its
        // own commit has to carry the reason rather than showing "failed" and nothing more (#217).
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("I had a look around the repository and it seems fine.");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.False(result.Succeeded);

        var page = await repository.Git.RunAsync(
            repository.Path, ["show", "HEAD:.kncode/runs/a3f21b9c.md"]);

        Assert.Contains(
            "The review step failed: the reviewer answered, but the tool could not read a verdict"
            + " from its answer.",
            page.StandardOutput);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewSucceeds_CommitsSubjectReview()
    {
        using var repository = await TempRepository.NewAsync();

        var agent = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.True(result.Succeeded);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.StartsWith("Review #31", subject);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWritesFiles_CommitsThemApartWithTheStepsTrailers()
    {
        // The reviewer was told to report and never to edit. Anything it wrote anyway is the step's
        // doing, so it rides in a commit of its own right after the review's, under the step's name,
        // rather than being absorbed by the next step's commit (ADR-013 §5).
        using var repository = await TempRepository.NewAsync();

        var run = RunWithAReview(repository.Path);
        var agent = ScriptedAgent.Editing(
            "notes.md", "the reviewer should not have written this", "PASS\n\nMust fix: none.");
        var result = await Runner(repository, agent).RunAsync(run, 3, Brief);

        Assert.True(result.Succeeded);
        Assert.Equal(["notes.md"], result.FilesCommittedApart);
        Assert.Equal(await repository.Commits.HeadAsync(repository.Path), result.Commit);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.StartsWith("Files left by the review", subject);

        var trailers = await repository.TrailersOfHeadAsync();

        Assert.Equal("review", trailers["Step"]);
        Assert.Equal("succeeded", trailers["Outcome"]);

        // The review's own commit is the apart commit's parent, and it does not carry the stray file.
        var own = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD^"]);

        Assert.DoesNotContain("notes.md", own.StandardOutput);
        Assert.Contains(".kncode/runs/a3f21b9c/004-review-claude.md", own.StandardOutput);

        // The next step commits against the apart commit and so does not carry the stray file either.
        var afterReview = run
            .Succeeded(3, result.Detail)
            .Recording(3, result.Commit, result.SessionId, result.RanWith, filesCommittedApart: result.FilesCommittedApart);

        var checkedResult = await Runner(repository, ScriptedAgent.Saying("PASS\ndotnet test"))
            .RunAsync(afterReview, 4, Brief);

        Assert.True(checkedResult.Succeeded);

        var next = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        Assert.DoesNotContain("notes.md", next.StandardOutput);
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
        var result = await Runner(repository, agent).RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.False(result.Succeeded);
        Assert.Equal(["notes.md"], result.FilesCommittedApart);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.StartsWith("Files left by the review", subject);
        Assert.Equal("failed", (await repository.TrailersOfHeadAsync())["Outcome"]);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewChangesNothing_MakesOneCommit()
    {
        // A review that leaves nothing behind makes its own single commit, as it always has: there is
        // no stray file to commit apart.
        using var repository = await TempRepository.NewAsync();

        var before = await repository.CommitCountAsync();
        var result = await Runner(repository, ScriptedAgent.Saying("PASS\n\nMust fix: none."))
            .RunAsync(RunWithAReview(repository.Path), 3, Brief);

        Assert.True(result.Succeeded);
        Assert.Empty(result.FilesCommittedApart);
        Assert.Equal(before + 1, await repository.CommitCountAsync());
        Assert.StartsWith("Review #31", (await repository.MessageOfHeadAsync()).Split('\n')[0]);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewChangesALockedFile_HoldsItInTheCommitApartAndDoesNotPush()
    {
        // A review's stray change to a locked file is held for the person exactly as an edit's is,
        // but it rides in the commit apart: that commit is the step's recorded commit, so a Drop at
        // the decision after the review reads the held file back from it (ADR-013 §5).
        using var repository = await TempOriginRepository.NewAsync("run/31-the-agent-steps-0badcafe");

        Directory.CreateDirectory(Path.Combine(repository.Directory, ".kncode"));
        await File.WriteAllTextAsync(
            Path.Combine(repository.Directory, LockedFiles.ListPath), "[locked]\nCLAUDE.md\n");
        await File.WriteAllTextAsync(Path.Combine(repository.Directory, "CLAUDE.md"), "rules\n");
        await repository.Git.RunAsync(repository.Directory, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Directory, ["commit", "--message", "The list"]);

        var agent = ScriptedAgent.Editing(
            "CLAUDE.md", "rules, rewritten by the review\n", "PASS\n\nMust fix: none.");
        var runner = new AgentStepRunner(
            new TestAgentRegistry(agent),
            repository.Commits,
            Record,
            new RunEventHub(),
            NullLogger<AgentStepRunner>.Instance,
            lockedFiles: new LockedFilesGuard(repository.Git));

        var run = RunWithAReview(repository.Directory) with { Branch = repository.Branch };
        var result = await runner.RunAsync(run, 3, Brief);

        Assert.True(result.Succeeded);
        Assert.Equal(["CLAUDE.md"], result.Held);
        Assert.Equal(["CLAUDE.md"], result.FilesCommittedApart);
        Assert.Equal(await repository.Commits.HeadAsync(repository.Directory), result.Commit);

        var trailers = await repository.Git.RunAsync(
            repository.Directory, ["log", "-1", "--format=%(trailers:key=Held,valueonly)"]);

        Assert.Equal("CLAUDE.md", trailers.StandardOutput.Trim());
        Assert.False(
            await repository.OriginHasBranchAsync(repository.Branch),
            "a held change reached the remote before the person answered");
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithAPlan_SendsThePlansText()
    {
        // The plan is the card restated at the front of the run, and the reviewer judges the change
        // against it. It is read back out of the plan step's commit rather than held in memory, so
        // a run restarted between the plan and the review still has it.
        using var repository = await TempRepository.NewAsync();

        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithAReview(repository.Path, baseCommit);

        var planner = ScriptedAgent.Saying("1. Only the reader.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var reviewed = await Runner(repository, reviewer).RunAsync(
            run.Succeeded(1, planned.Detail).Recording(1, planned.Commit, planned.SessionId),
            3,
            Brief);

        Assert.True(reviewed.Succeeded);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains("1. Only the reader.", prompt);
        Assert.Contains("<plan>", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithoutAPlan_SaysThereWasNone()
    {
        // A Review placed before any Plan step still runs. It is told no plan was recorded and no
        // words came from the step before it, rather than handed empty tags to interpret.
        using var repository = await TempRepository.NewAsync();

        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var agent = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var result = await Runner(repository, agent).RunAsync(
            RunWithAReview(repository.Path, baseCommit), 3, Brief);

        Assert.True(result.Succeeded);

        var prompt = Assert.Single(agent.Prompts);

        Assert.Contains("(No plan was recorded for this run.)", prompt);
        Assert.Contains("(No words from the step before this one.)", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithOnlyAnOlderPlan_SaysThereWasNone()
    {
        // The plan lookup walks back no further than the most recent Plan step, whether or not it
        // left a file: an older plan is not this run's plan, and its words would be presented as
        // though it were. The plan step that ran and left no commit is the case this pins.
        using var repository = await TempRepository.NewAsync();

        var run = NewRun(repository.Path) with
        {
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Plan,
                RunStepKind.Review,
                RunStepKind.Land)),
        };

        var first = ScriptedAgent.Saying("1. Only the reader.\nAssumptions: none");
        var planned = await Runner(repository, first).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        // The premise: the first plan really left words behind, so their absence below is the
        // lookup's doing rather than an empty file's.
        Assert.NotNull(planned.Commit);

        // A second plan step ran and succeeded, but its commit could not be written.
        var afterSecondPlan = run
            .Succeeded(1, planned.Detail)
            .Recording(1, planned.Commit, planned.SessionId)
            .Succeeded(2, "Read the card and wrote a plan in 9s.");

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var reviewed = await Runner(repository, reviewer).RunAsync(afterSecondPlan, 3, Brief);

        Assert.True(reviewed.Succeeded);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.DoesNotContain("1. Only the reader.", prompt);
        Assert.Contains("(No plan was recorded for this run.)", prompt);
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
        var result = await Runner(repository, agent).RunAsync(
            RunWithAReview(repository.Path, baseCommit), 3, Brief);

        Assert.True(result.Succeeded);

        var prompt = Assert.Single(agent.Prompts);

        Assert.Contains("src/Reader.cs", prompt);
        Assert.Contains("+two", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewCommitCannotBeWritten_Fails()
    {
        // A Review's entire product is its words, and they travel in the commit it writes. A commit
        // that could not be written leaves the next step nothing to read, so the Review fails
        // itself, and an ordinary retry re-runs this step rather than the Fix after it.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithAReview(repository.Path, baseCommit);

        var reviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await Runner(repository, reviewer, new CommitsThatCannotWrite(repository.Commits))
            .RunAsync(run, 3, Brief);

        Assert.False(reviewed.Succeeded);
        Assert.Null(reviewed.Commit);
        Assert.Null(reviewed.Verdict);
        Assert.Contains(
            "Its words could not be sealed by a commit, so no later step could read them.", reviewed.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWordsFileCannotBeWritten_FailsAndCommitsAsFailed()
    {
        // Losing the words file leaves the next step nothing to read just as a lost commit does, so
        // the Review fails. Its commit is still written, and says so, so the branch and the store
        // agree.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithAReview(repository.Path, baseCommit);

        Directory.CreateDirectory(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c", "004-review-claude.md"));

        var reviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await Runner(repository, reviewer).RunAsync(run, 3, Brief);

        var subject = (await repository.MessageOfHeadAsync()).Split('\n')[0];

        Assert.False(reviewed.Succeeded);
        Assert.NotNull(reviewed.Commit);
        Assert.StartsWith("Failed review", subject);
        Assert.Equal("failed", (await repository.TrailersOfHeadAsync())["Outcome"]);
        Assert.Contains(
            "Its words could not be written to its file, so no later step could read them.", reviewed.Detail);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewLeftNoWords_FailsWithoutAskingTheAgent()
    {
        // Since #196 a Review that loses its words fails itself, so a Fix after it is only reached
        // on a run built by hand to reach the guard. The step must not be sent a placeholder and
        // then excuse an empty result: it fails without running, and the run stops with a sentence
        // saying why.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAFix(repository.Path);

        var before = await BeforeTheFixAsync(repository, run);

        // A review with no commit, and so no file for the fix to read: what a run stored before
        // #196 could leave behind.
        before = before.WithStep(3, step => step with { Commit = null });

        var fixer = ScriptedAgent.Saying("Nothing to fix.");
        var fixedResult = await Runner(repository, fixer).RunAsync(before, 4, Brief);

        Assert.False(fixedResult.Succeeded);
        Assert.Empty(fixer.Prompts);
        Assert.Contains("left no words", fixedResult.Detail);
    }
}
