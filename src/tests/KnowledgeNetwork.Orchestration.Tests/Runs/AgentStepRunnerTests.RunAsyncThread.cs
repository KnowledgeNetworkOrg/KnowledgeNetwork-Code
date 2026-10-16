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
    public async Task RunAsync_FixAfterACheckDecision_SendsTheFixAfterCheckPromptWithTheAnswer()
    {
        // A Fix after a check-loop Decide answers the failing Check, handed both that Check's words
        // and the person's answer at the decision, exactly as a Fix after a Check always is (#195).
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);

        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Land)),
        })
            .WithStep(5, step => step with { Origin = RunStepOrigin.CheckLoop, Round = LoopRules.Check.Limit!.Value });

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done."));
        run = await RanAsync(repository, run, 3, ScriptedAgent.Saying("PASS\n\nMust fix: none."));

        var checker = ScriptedAgent.Saying("FAIL\nReaderTests fails.");
        var checkedResult = await Runner(repository, checker).RunAsync(run, 4, Brief);

        Assert.NotNull(checkedResult.Commit);

        var answer = "Fix the reader; leave the test alone.";
        var decided = await AnsweredAsync(repository, After(run, (4, checkedResult)), 5, answer);

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        var fixedResult = await Runner(repository, fixer).RunAsync(decided, 6, Brief);

        Assert.True(fixedResult.Succeeded);
        Assert.Equal(
            AgentPrompts.FixAfterCheck(Brief, "FAIL\nReaderTests fails.", answer),
            Assert.Single(fixer.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondReview_SendsTheEarlierReviewsFile()
    {
        // A repeat review is handed the earlier review so it can restate what is still open
        // instead of raising everything again or silently dropping something.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithTwoRounds(repository.Path, baseCommit);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        var firstReviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var first = await Runner(repository, firstReviewer).RunAsync(
            After(run, (1, planned), (2, edited)), 3, Brief);

        Assert.True(first.Succeeded);

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "fixed 1");
        var fixedResult = await Runner(repository, fixer).RunAsync(
            After(run, (1, planned), (2, edited), (3, first)), 4, Brief);

        Assert.True(fixedResult.Succeeded);

        var secondReviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var second = await Runner(repository, secondReviewer).RunAsync(
            After(run, (1, planned), (2, edited), (3, first), (4, fixedResult)), 5, Brief);

        Assert.True(second.Succeeded);

        var prompt = Assert.Single(secondReviewer.Prompts);

        Assert.Contains("<review-thread>", prompt);
        Assert.Contains("src/Reader.cs:2 does not buffer.", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_AdjacentReviews_DoesNotRepeatTheStepBeforeIt()
    {
        // Two Reviews in a row resolve to the same earlier step, so the second must not be handed
        // its predecessor twice under two headings — once as the previous step and once as an
        // earlier review — which would pay for the same text twice and describe it two ways.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithTwoReviews(repository.Path, baseCommit);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        var firstReviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var first = await Runner(repository, firstReviewer).RunAsync(
            After(run, (1, planned), (2, edited)), 3, Brief);

        Assert.True(first.Succeeded);

        var secondReviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var second = await Runner(repository, secondReviewer).RunAsync(
            After(run, (1, planned), (2, edited), (3, first)), 4, Brief);

        Assert.True(second.Succeeded);

        var prompt = Assert.Single(secondReviewer.Prompts);

        Assert.Contains("<previous-step>", prompt);
        Assert.Contains("src/Reader.cs:2 does not buffer.", prompt);
        Assert.DoesNotContain("<review-thread>", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_FirstReview_DoesNotSendAnEarlierReview()
    {
        // There is nothing earlier to restate on the run's first review, and the prompt does not
        // pretend otherwise with empty tags.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithAReview(repository.Path, baseCommit);

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var reviewed = await Runner(repository, reviewer).RunAsync(run, 3, Brief);

        Assert.True(reviewed.Succeeded);
        Assert.DoesNotContain("<review-thread>", Assert.Single(reviewer.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_ThirdRound_SendsEveryEarlierRound()
    {
        // #212: a review loop reads as one thread. Round 3's Review is handed the workflow's review
        // and both earlier rounds' fixes and reviews, not only the last review, so a reason the
        // round-1 fix gave for leaving a finding still reaches it two rounds later. Round 3's Fix is
        // handed the rounds before the review it answers, and that review only once.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithALoop(
            repository.Path,
            baseCommit,
            (RunStepOrigin.ReviewLoop, 1),
            (RunStepOrigin.ReviewLoop, 1),
            (RunStepOrigin.ReviewLoop, 2),
            (RunStepOrigin.ReviewLoop, 2),
            (RunStepOrigin.ReviewLoop, 3),
            (RunStepOrigin.ReviewLoop, 3));

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done."));
        run = await RanAsync(repository, run, 3, ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.\n2. No test for empty files."));
        run = await RanAsync(repository, run, 4, ScriptedAgent.Saying(
            "1. fixed\n2. not fixed: an empty file never reaches the reader."));
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. No test for empty files. (again)"));
        run = await RanAsync(repository, run, 6, ScriptedAgent.Saying("1. not fixed: still unreachable."));
        run = await RanAsync(repository, run, 7, ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. The reader leaks its handle."));

        var thirdFixer = ScriptedAgent.Saying("1. fixed");
        run = await RanAsync(repository, run, 8, thirdFixer);

        var thirdReviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        await RanAsync(repository, run, 9, thirdReviewer);

        var review = Assert.Single(thirdReviewer.Prompts);

        Assert.Contains("<entry step=\"Review, round 0 (the workflow's own)\">", review);
        Assert.Contains("src/Reader.cs:2 does not buffer.", review);
        Assert.Contains("<entry step=\"Fix, round 1\">", review);
        Assert.Equal(1, CountOf("an empty file never reaches the reader.", review));
        Assert.Contains("<entry step=\"Review, round 1\">", review);
        Assert.Contains("<entry step=\"Fix, round 2\">", review);
        Assert.Contains("<entry step=\"Review, round 2\">", review);
        Assert.DoesNotContain("<entry step=\"Fix, round 3\">", review);

        var fix = Assert.Single(thirdFixer.Prompts);

        Assert.Contains("<entry step=\"Review, round 0 (the workflow's own)\">", fix);
        Assert.Contains("an empty file never reaches the reader.", fix);
        Assert.Contains("<entry step=\"Fix, round 2\">", fix);
        Assert.DoesNotContain("<entry step=\"Review, round 2\">", fix);
        Assert.Equal(1, CountOf("The reader leaks its handle.", fix));
    }

    [NeedsGitFact]
    public async Task RunAsync_TwoDecisions_SendsTheOlderDecisionsWordsInTheThread()
    {
        // Only the nearest gate's answer travels as the person's answer. An older decision's words are
        // what the person said then, and reach later rounds inside the thread, once.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(7, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(8, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 })
            .WithStep(9, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 });

        run = await BeforeTheFixAsync(repository, run);
        run = await AnsweredAsync(repository, run, 4, "The first answer: keep the reader.");
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying("1. fixed"));
        run = await RanAsync(repository, run, 6, ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer. (again)"));
        run = await AnsweredAsync(repository, run, 7, "The second answer: one more try.");
        run = await RanAsync(repository, run, 8, ScriptedAgent.Saying("1. fixed"));

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        await RanAsync(repository, run, 9, reviewer);

        var prompt = Assert.Single(reviewer.Prompts);
        var thread = prompt.IndexOf("<review-thread>", StringComparison.Ordinal);

        Assert.Contains("<entry step=\"Decision after round 0: the person chose Continue with feedback\">", prompt);
        Assert.Equal(1, CountOf("The first answer: keep the reader.", prompt));
        Assert.True(
            prompt.IndexOf("The first answer", StringComparison.Ordinal) > thread,
            "the older decision's words are inside the thread");

        Assert.Contains("<entry step=\"Decision after round 1: the person chose Continue with feedback\">", prompt);
        Assert.Equal(1, CountOf("The second answer: one more try.", prompt));
        Assert.True(
            prompt.IndexOf("The second answer", StringComparison.Ordinal) < thread,
            "the nearest decision's words travel as the person's answer, before the thread");
    }

    [NeedsGitFact]
    public async Task RunAsync_DecisionWithNoStoredChoice_NamesNoChoiceInTheThread()
    {
        // A decision sealed before its choice was written (#194) has none to read back, and the
        // reviewer must not be told the person chose Continue with feedback.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        run = await BeforeTheFixAsync(repository, run);
        run = await AnsweredAsync(repository, run, 4, "Keep the reader.", choice: null);
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying("1. fixed"));

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        await RanAsync(repository, run, 6, reviewer);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains("<entry step=\"Decision after round 0\">", prompt);
        Assert.DoesNotContain("Decision after round 0: the person chose", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterAFlaggedFix_SendsTheFlaggedFixInItsThread()
    {
        // A Fix that raised a flag and was answered with Continue with feedback is skipped when the
        // next Fix finds the review it answers, but what it said is not lost: it is in the thread,
        // beside the decision, and the review it skipped to is handed once, as the review.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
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
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 })
            .WithStep(7, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 });

        run = await BeforeTheFixAsync(repository, run);
        run = await RanAsync(repository, run, 4, ScriptedAgent.Saying(
            "FLAG: test-contract: may I change the promised test?"));
        run = await AnsweredAsync(repository, run, 5, "Leave the test alone.");

        var fixer = ScriptedAgent.Saying("1. not fixed: the person said to leave it.");
        await RanAsync(repository, run, 6, fixer);

        var prompt = Assert.Single(fixer.Prompts);

        Assert.Contains("<entry step=\"Fix, round 1\">", prompt);
        Assert.Contains("may I change the promised test?", prompt);
        Assert.Contains("<entry step=\"Decision after round 1: the person chose Continue with feedback\">", prompt);
        Assert.DoesNotContain("<entry step=\"Review, round 0 (the workflow's own)\">", prompt);
        Assert.Equal(1, CountOf("src/Reader.cs:2 does not buffer.", prompt));
        Assert.True(
            prompt.IndexOf("<review-thread>", StringComparison.Ordinal)
                < prompt.IndexOf("<review>", StringComparison.Ordinal),
            "the thread sits before the review the fix answers");
    }

    [NeedsGitFact]
    public async Task RunAsync_ThreadEntryWithoutWords_SaysWhyAndLogsALostFile()
    {
        // Reading never blocks a step, and an entry is never presented as silence it was not. A
        // step that sealed no commit left no words; an agent's file missing from its commit is a
        // lost file, named and logged; a person who answered with nothing gave no words.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(7, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 })
            .WithStep(8, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 });

        run = await BeforeTheFixAsync(repository, run);
        run = await AnsweredAsync(repository, run, 4, "");
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying("1. fixed, said by the lost file"));
        run = await RanAsync(repository, run, 6, ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. Said by the review that sealed nothing."));
        run = await RanAsync(repository, run, 7, ScriptedAgent.Saying("1. fixed"));
        run = run.WithStep(6, step => step with { Commit = null });

        var log = new RecordingLogger<AgentStepRunner>();
        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");

        var reviewed = await new AgentStepRunnerBuilder(
            new TestAgentRegistry(reviewer),
            new CommitsThatLoseAFile(repository.Commits, StepFiles.PathOf(run, run.Steps[5].Id, run.Steps[5])))
            .WithLogger(log)
            .Build()
            .RunAsync(run, 8, Brief);

        Assert.True(reviewed.Succeeded);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains("(The person gave no words.)", prompt);
        Assert.Contains("(Its words could not be read.)", prompt);
        Assert.DoesNotContain("said by the lost file", prompt);
        Assert.Contains("(This step left no words.)", prompt);
        Assert.DoesNotContain("Said by the review that sealed nothing.", prompt);

        Assert.Contains(log.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("for the review thread"));
    }

    [NeedsGitFact]
    public async Task RunAsync_ThreadEntryThatCannotBeRead_SaysSoAndRunsWithoutIt()
    {
        // A read that fails outright, not one that comes back empty, still never blocks a step:
        // the decision's words are named as unreadable, logged, and the review runs on.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(7, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 })
            .WithStep(8, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 });

        run = await BeforeTheFixAsync(repository, run);
        run = await AnsweredAsync(repository, run, 4, "Keep the old reader.");
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying("1. fixed"));
        run = await RanAsync(repository, run, 6, ScriptedAgent.Saying(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:3 still allocates."));
        run = await RanAsync(repository, run, 7, ScriptedAgent.Saying("1. fixed"));

        var log = new RecordingLogger<AgentStepRunner>();
        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");

        var reviewed = await new AgentStepRunnerBuilder(
            new TestAgentRegistry(reviewer),
            new CommitsThatCannotReadAnswers(repository.Commits))
            .WithLogger(log)
            .Build()
            .RunAsync(run, 8, Brief);

        Assert.True(reviewed.Succeeded);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains("Decision after round 0: the person chose Continue with feedback", prompt);
        Assert.Contains("(Its words could not be read.)", prompt);
        Assert.DoesNotContain("Keep the old reader.", prompt);
        Assert.Contains("src/Reader.cs:3 still allocates.", prompt);

        Assert.Contains(log.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("for the review thread"));
    }

    [NeedsGitFact]
    public async Task RunAsync_FirstRoundFix_SendsNoThread()
    {
        // The loop's first Fix answers the only review there is, which it is already handed, so its
        // prompt is exactly the one it was before the thread existed.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunWithALoop(repository.Path, baseCommit, (RunStepOrigin.ReviewLoop, 1));

        var reviewed = await BeforeTheFixAsync(repository, run);

        var fixer = ScriptedAgent.Saying("1. fixed\nAssumptions: none");
        await Runner(repository, fixer).RunAsync(reviewed, 4, Brief);

        Assert.Equal(
            AgentPrompts.Fix(
                Brief,
                "1. Buffer the reads.\nAssumptions: none",
                "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer."),
            Assert.Single(fixer.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_AfterADecision_SendsTheDecisionsChoice()
    {
        // A person's Continue with feedback reaches every later round, not only the step directly
        // after it. Its words are handed once, as the person's answer; the thread says where it fell.
        // The round-1 Fix directly after the decision has nothing else earlier to read, so it is
        // handed no thread at all: a thread of only that pointer would say nothing new.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        var reviewed = await BeforeTheFixAsync(repository, run);
        var answer = "Keep going; the empty-file test can wait.";
        var decided = await AnsweredAsync(repository, reviewed, 4, answer);

        var fixer = ScriptedAgent.Saying("1. fixed\nAssumptions: none");
        var fixedResult = await Runner(repository, fixer).RunAsync(decided, 5, Brief);

        Assert.Equal(
            AgentPrompts.Fix(
                Brief,
                "1. Buffer the reads.\nAssumptions: none",
                "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.",
                answer),
            Assert.Single(fixer.Prompts));

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        await Runner(repository, reviewer).RunAsync(After(decided, (5, fixedResult)), 6, Brief);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains("<entry step=\"Decision after round 0: the person chose Continue with feedback\">", prompt);
        Assert.Contains("(Handed to you above, as the person's answer.)", prompt);
        Assert.Equal(1, CountOf(answer, prompt));
    }

    [NeedsGitFact]
    public async Task RunAsync_AfterAWordlessDecision_SendsTheFirstFixNoThread()
    {
        // Continue with feedback sent with no words leaves no answer to hand on, and the decision alone
        // says nothing the round-1 Fix needs: it is running, so the person continued. It keeps the
        // first round's prompt rather than a thread of one empty decision.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        var reviewed = await BeforeTheFixAsync(repository, run);
        var decided = await AnsweredAsync(repository, reviewed, 4, "");

        var fixer = ScriptedAgent.Saying("1. fixed\nAssumptions: none");
        await Runner(repository, fixer).RunAsync(decided, 5, Brief);

        Assert.Equal(
            AgentPrompts.Fix(
                Brief,
                "1. Buffer the reads.\nAssumptions: none",
                "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer."),
            Assert.Single(fixer.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondLoop_StartsAThreadOfItsOwn()
    {
        // A Review the workflow wrote ends the walk back, so a second review loop down a list a
        // person wrote is not handed the first loop's rounds.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        var reviewed = await BeforeTheFixAsync(repository, run);

        var second = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. The second loop's finding.");
        var secondReview = await Runner(repository, second).RunAsync(reviewed, 4, Brief);

        var fixer = ScriptedAgent.Saying("1. fixed");
        var fixedResult = await Runner(repository, fixer).RunAsync(After(reviewed, (4, secondReview)), 5, Brief);

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        await Runner(repository, reviewer).RunAsync(After(reviewed, (4, secondReview), (5, fixedResult)), 6, Brief);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains("<entry step=\"Review, round 0 (the workflow's own)\">", prompt);
        Assert.Contains("The second loop's finding.", prompt);
        Assert.DoesNotContain("src/Reader.cs:2 does not buffer.", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterApprove_SendsThePersonsAnswerBesideThePlan()
    {
        // The card's own Done when: a Plan → Approve → Edit list, an answer that says something the
        // plan does not, and the edit's agent handed the person's words beside the plan rather than
        // in its place. Both are read out of the commits that sealed them.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAGate(repository.Path);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        var answer = "Do not buffer. The files are tiny; keep the old reader.";
        var approved = await AnsweredAsync(repository, After(run, (1, planned)), 2, answer);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(approved, 3, Brief);

        Assert.True(edited.Succeeded);

        var prompt = Assert.Single(editor.Prompts);

        Assert.Equal(AgentPrompts.Edit(Brief, "1. Buffer the reads.\nAssumptions: none", answer), prompt);
        Assert.Contains("1. Buffer the reads.", prompt);
        Assert.Contains(answer, prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_TwoGatesBefore_SendsOnlyTheNearestAnswer()
    {
        // The answer reaches every later agent step, not only the one directly after the gate, and
        // it is the nearest gate's alone: an older answer the person has since followed with
        // another is not their latest word, and stacking the two would leave the agent to choose.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithTwoGates(repository.Path);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);
        var first = await AnsweredAsync(repository, After(run, (1, planned)), 2, "The first answer.");

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(first, 3, Brief);
        var second = await AnsweredAsync(repository, After(first, (3, edited)), 4, "The second answer.");

        var reeditor = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done again.");
        var reedited = await Runner(repository, reeditor).RunAsync(second, 5, Brief);

        Assert.True(reedited.Succeeded);

        var checker = ScriptedAgent.Saying("PASS\ndotnet test");
        var checkedResult = await Runner(repository, checker).RunAsync(After(second, (5, reedited)), 6, Brief);

        Assert.True(checkedResult.Succeeded);

        var prompt = Assert.Single(checker.Prompts);

        Assert.Contains("The second answer.", prompt);
        Assert.DoesNotContain("The first answer.", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_WordlessAccept_KeepsTheEarlierGatesAnswer()
    {
        // A review-loop Accept sent with no words says only that the run carries on, so the step
        // after it keeps the earlier gate's answer rather than being handed a silence in place of
        // what the person said.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await AnsweredAsync(repository, run, 2, "Keep the old reader.");
        run = await RanAsync(repository, run, 3, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done."));
        run = await AnsweredAsync(repository, run, 5, "", choice: DecideAnswer.ContinueWithoutResolution);

        var checker = ScriptedAgent.Saying("PASS\ndotnet test");
        await Runner(repository, checker).RunAsync(run, 6, Brief);

        var prompt = Assert.Single(checker.Prompts);

        Assert.Contains("Keep the old reader.", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_WordlessContinueWithFeedback_KeepsItAsTheLatestWord()
    {
        // Only an Accept with no words is skipped. A Continue with feedback is the person choosing
        // the loop, so even with nothing written it is their latest word, and the step after it is
        // not handed the earlier gate's answer.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = (NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Approve,
                RunStepKind.Check,
                RunStepKind.Land)),
        })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await AnsweredAsync(repository, run, 2, "Keep the old reader.");
        run = await RanAsync(repository, run, 3, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done."));
        run = await AnsweredAsync(repository, run, 5, "", choice: DecideAnswer.ContinueWithFeedback);

        var checker = ScriptedAgent.Saying("PASS\ndotnet test");
        await Runner(repository, checker).RunAsync(run, 6, Brief);

        var prompt = Assert.Single(checker.Prompts);

        Assert.DoesNotContain("Keep the old reader.", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterReviewWithAGateBefore_SendsTheAnswer()
    {
        // PromptAsync builds a Fix after a Review in a return of its own, so the answer has to be
        // passed there too. This is the review loop's Decide: a gate between a Review and
        // its Fix.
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
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

        var reviewed = await BeforeTheFixAsync(repository, run);
        var answer = "Leave finding 1; the files are tiny.";
        var decided = await AnsweredAsync(repository, reviewed, 4, answer);

        var fixer = ScriptedAgent.Saying("1. not fixed: the person said to leave it.\nAssumptions: none");
        await Runner(repository, fixer).RunAsync(decided, 5, Brief);

        Assert.Equal(
            AgentPrompts.Fix(
                Brief,
                "1. Buffer the reads.\nAssumptions: none",
                "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.",
                answer),
            Assert.Single(fixer.Prompts));
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithAGateBefore_SendsTheAnswer()
    {
        // A Review is built in a return of its own as well.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Approve,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        var answer = "Unbuffered is what I asked for.";
        var approved = await AnsweredAsync(repository, After(run, (1, planned), (2, edited)), 3, answer);

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        await Runner(repository, reviewer).RunAsync(approved, 4, Brief);

        var prompt = Assert.Single(reviewer.Prompts);

        Assert.Contains($"<person-answer>\n{answer}\n</person-answer>", prompt.Replace("\r\n", "\n"));
        Assert.Contains("judge the change against the person's answer", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckWithAGateBefore_SendsTheAnswerAsContext()
    {
        // The Check loop's Fix is the third return of its own. It is handed the answer given at a
        // gate before the Edit, as context only, since nobody reviews what it changes.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = NewRun(repository.Path) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Edit,
                RunStepKind.Land)),
        };

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var answer = "Also rename the reader.";
        var approved = await AnsweredAsync(repository, After(run, (1, planned)), 2, answer);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(approved, 3, Brief);

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var reviewed = await Runner(repository, reviewer).RunAsync(After(approved, (3, edited)), 4, Brief);

        var checkReply = "FAIL\nReaderTests fails.";
        var checker = ScriptedAgent.Saying(checkReply);
        var checkedResult = await Runner(repository, checker).RunAsync(
            After(approved, (3, edited), (4, reviewed)), 5, Brief);

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Fixed the test.");
        await Runner(repository, fixer).RunAsync(
            After(approved, (3, edited), (4, reviewed), (5, checkedResult)), 6, Brief);

        var prompt = Assert.Single(fixer.Prompts);

        Assert.Equal(AgentPrompts.FixAfterCheck(Brief, checkReply, answer), prompt);
        Assert.Contains("It does not widen what this step may change", prompt);
    }

    [NeedsGitFact]
    public async Task RunAsync_AnswerCannotBeRead_LogsAndRunsWithoutIt()
    {
        // Reading never blocks a step. An answer that cannot be read is a warning in the log, and
        // the step runs on the plan alone rather than failing over words it was only being handed.
        using var repository = await TempRepository.NewAsync();
        var run = RunWithAGate(repository.Path);

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);
        var approved = await AnsweredAsync(repository, After(run, (1, planned)), 2, "Keep the old reader.");

        var log = new RecordingLogger<AgentStepRunner>();
        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");

        var runner = new AgentStepRunnerBuilder(
            new TestAgentRegistry(editor),
            new CommitsThatCannotReadAnswers(repository.Commits))
            .WithLogger(log)
            .Build();

        var edited = await runner.RunAsync(approved, 3, Brief);

        Assert.True(edited.Succeeded);
        Assert.Equal(
            AgentPrompts.Edit(Brief, "1. Buffer the reads.\nAssumptions: none"),
            Assert.Single(editor.Prompts));

        Assert.Contains(log.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("could not read the answer"));
    }

    /// <summary>A run with a gate between its Plan and its Edit: Approve at 2, Edit at 3.</summary>
    private static Run RunWithAGate(string? directory) =>
        NewRun(directory) with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

    /// <summary>
    /// A run with two gates, at 2 and 4, and a Check at 6 that is not directly after either.
    /// </summary>
    private static Run RunWithTwoGates(string? directory) =>
        NewRun(directory) with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Approve,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

    /// <summary>A run whose second Review directly follows the first, at position 4.</summary>
    private static Run RunWithTwoReviews(string? directory, string? baseCommit = null) =>
        NewRun(directory) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

    /// <summary>
    /// A run whose workflow Review at 3 is followed by the review loop's steps, alternating Fix and
    /// Review from 4, each with the origin and round given, then Check and Land.
    /// </summary>
    private static Run RunWithALoop(
        string? directory,
        string? baseCommit,
        params (RunStepOrigin Origin, int Round)[] loop)
    {
        var kinds = new List<RunStepKind>
        {
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review,
        };

        kinds.AddRange(loop.Select((_, index) => index % 2 == 0 ? RunStepKind.Edit : RunStepKind.Review));
        kinds.Add(RunStepKind.Check);
        kinds.Add(RunStepKind.Land);

        var run = NewRun(directory) with { BaseCommit = baseCommit, Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds([.. kinds])) };

        for (var index = 0; index < loop.Length; index++)
        {
            var (origin, round) = loop[index];

            run = run.WithStep(4 + index, step => step with { Origin = origin, Round = round });
        }

        return run;
    }

    /// <summary>How many times some text appears in a prompt.</summary>
    private static int CountOf(string text, string prompt)
    {
        var count = 0;

        for (var at = prompt.IndexOf(text, StringComparison.Ordinal);
            at >= 0;
            at = prompt.IndexOf(text, at + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>A run whose second Review follows the Fix that answered the first, at position 5.</summary>
    private static Run RunWithTwoRounds(string? directory, string? baseCommit = null) =>
        NewRun(directory) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        };
}
