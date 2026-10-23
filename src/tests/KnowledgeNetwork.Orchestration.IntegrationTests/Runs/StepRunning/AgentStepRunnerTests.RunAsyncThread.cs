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

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed partial class AgentStepRunnerTests
{
    [NeedsGitFact]
    public async Task RunAsync_FixAfterACheckDecision_SendsTheFixAfterCheckPromptWithTheAnswer()
    {
        // A Fix after a check-loop Decide answers the failing Check, handed both that Check's words
        // and the person's answer at the decision, exactly as a Fix after a Check always is (#195).
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(5, step => step with { Origin = RunStepOrigin.CheckLoop, Round = LoopRules.Check.Limit!.Value });

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done."));
        run = await RanAsync(repository, run, 3, ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none."));

        var checker = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons, "FAIL", "FAIL\nReaderTests fails.", failures: ["ReaderTests fails."]);
        var checkedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(checker), repository.Commits)
            .Build()
            .RunAsync(run, 4, Brief);

        checkedResult.Commit.ShouldNotBeNull();

        var answer = "Fix the reader; leave the test alone.";
        var decided = await AnsweredAsync(repository, After(run, (4, checkedResult)), 5, answer);

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(decided, 6, Brief);

        fixedResult.Succeeded.ShouldBeTrue();
        fixer.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.FixAfterCheck(
            Brief, "FAIL\nReaderTests fails.", answer, FindingsLedger.ForStep(decided, 6)));
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondReview_SendsTheEarlierReviewsFile()
    {
        // A repeat review is handed the earlier review so it can restate what is still open
        // instead of raising everything again or silently dropping something.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 2, Brief);

        var firstReviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:2 does not buffer.");
        var first = await new AgentStepRunnerBuilder(new TestAgentRegistry(firstReviewer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited)), 3, Brief);

        first.Succeeded.ShouldBeTrue();

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "fixed 1");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited), (3, first)), 4, Brief);

        fixedResult.Succeeded.ShouldBeTrue();

        var secondReviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        var second = await new AgentStepRunnerBuilder(new TestAgentRegistry(secondReviewer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited), (3, first), (4, fixedResult)), 5, Brief);

        second.Succeeded.ShouldBeTrue();

        var prompt = secondReviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("<review-thread>", Case.Sensitive);
        prompt.ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_AdjacentReviews_DoesNotRepeatTheStepBeforeIt()
    {
        // Two Reviews in a row resolve to the same earlier step, so the second must not be handed
        // its predecessor twice under two headings — once as the previous step and once as an
        // earlier review — which would pay for the same text twice and describe it two ways.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 2, Brief);

        var firstReviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:2 does not buffer.");
        var first = await new AgentStepRunnerBuilder(new TestAgentRegistry(firstReviewer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited)), 3, Brief);

        first.Succeeded.ShouldBeTrue();

        var secondReviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:2 does not buffer.");
        var second = await new AgentStepRunnerBuilder(new TestAgentRegistry(secondReviewer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited), (3, first)), 4, Brief);

        second.Succeeded.ShouldBeTrue();

        var prompt = secondReviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("<previous-step>", Case.Sensitive);
        prompt.ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
        prompt.ShouldNotContain("<review-thread>", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FirstReview_DoesNotSendAnEarlierReview()
    {
        // There is nothing earlier to restate on the run's first review, and the prompt does not
        // pretend otherwise with empty tags.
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

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        var reviewed = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 3, Brief);

        reviewed.Succeeded.ShouldBeTrue();
        reviewer.Prompts.ShouldHaveSingleItem().ShouldNotContain("<review-thread>", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewOfTheBlock_IsHandedTheEditsWordsAndNotTheChecks()
    {
        // The first review covers the whole change, so it answers the Edit and not the Check before it.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews).AllowingFixes(5),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Buffered the reads."));
        run = await RanAsync(repository, run, 3, ScriptedAgent.Checking(AgentStepRunnerBuilder.Buttons, "PASS", "The checks passed."));

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        await RanAsync(repository, run, 4, reviewer);

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("Buffered the reads.", Case.Sensitive);
        prompt.ShouldNotContain("The checks passed.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewAloneAfterTestFixes_SendsTheChecksAndFixesInItsThread()
    {
        // The reviewers see why each test Fix was made, labelled by the one sequence of rounds that
        // runs across the block.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews).AllowingFixes(5),
                StepBuilder.Edit().Named("Fix").InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1)
                    .InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1)
                    .InTheBlock(RunStepBlockPart.Reviews).AllowingFixes(5),
                StepBuilder.Check().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1)
                    .InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Edit().Named("Fix").InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 2)
                    .InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Check().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 2)
                    .InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 3)
                    .InTheBlock(RunStepBlockPart.Reviews).AllowingFixes(5),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Buffered the reads."));
        run = await RanAsync(repository, run, 3, ScriptedAgent.Checking(AgentStepRunnerBuilder.Buttons, "PASS", "The first checks passed."));
        run = await RanAsync(repository, run, 4, ScriptedAgent.Reviewing(
            AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:2 does not buffer."));
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying("1. fixed"));
        run = await RanAsync(repository, run, 6, ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none."));

        var failing = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(ScriptedAgent.Checking(
                    AgentStepRunnerBuilder.Buttons, "FAIL", "The reader test fails.", failures: ["ReaderTests.Buffers"])),
                repository.Commits)
            .Build()
            .RunAsync(run, 7, Brief);

        run = After(run, (7, failing));
        run = await RanAsync(repository, run, 8, ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Fixed the reader test."));
        run = await RanAsync(repository, run, 9, ScriptedAgent.Checking(AgentStepRunnerBuilder.Buttons, "PASS", "The last checks passed."));

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        await RanAsync(repository, run, 10, reviewer);

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("Fixed the reader test.", Case.Sensitive);
        prompt.ShouldContain("<entry step=\"Check, round 1\">", Case.Sensitive);
        prompt.ShouldContain("<entry step=\"Check, round 2\">", Case.Sensitive);
        prompt.ShouldContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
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
        run = await RanAsync(repository, run, 3, ScriptedAgent.Reviewing(
            AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:2 does not buffer.\n2. No test for empty files."));
        run = await RanAsync(repository, run, 4, ScriptedAgent.Saying(
            "1. fixed\n2. not fixed: an empty file never reaches the reader."));
        run = await RanAsync(repository, run, 5, ScriptedAgent.Reviewing(
            AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. No test for empty files. (again)"));
        run = await RanAsync(repository, run, 6, ScriptedAgent.Saying("1. not fixed: still unreachable."));
        run = await RanAsync(repository, run, 7, ScriptedAgent.Reviewing(
            AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. The reader leaks its handle."));

        var thirdFixer = ScriptedAgent.Saying("1. fixed");
        run = await RanAsync(repository, run, 8, thirdFixer);

        var thirdReviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        await RanAsync(repository, run, 9, thirdReviewer);

        var review = thirdReviewer.Prompts.ShouldHaveSingleItem();

        review.ShouldContain("<entry step=\"Review, round 0 (the workflow's own)\">", Case.Sensitive);
        review.ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
        review.ShouldContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
        CountOf("an empty file never reaches the reader.", review).ShouldBe(1);
        review.ShouldContain("<entry step=\"Review, round 1\">", Case.Sensitive);
        review.ShouldContain("<entry step=\"Fix, round 2\">", Case.Sensitive);
        review.ShouldContain("<entry step=\"Review, round 2\">", Case.Sensitive);
        review.ShouldNotContain("<entry step=\"Fix, round 3\">", Case.Sensitive);

        var fix = thirdFixer.Prompts.ShouldHaveSingleItem();

        fix.ShouldContain("<entry step=\"Review, round 0 (the workflow's own)\">", Case.Sensitive);
        fix.ShouldContain("an empty file never reaches the reader.", Case.Sensitive);
        fix.ShouldContain("<entry step=\"Fix, round 2\">", Case.Sensitive);
        fix.ShouldNotContain("<entry step=\"Review, round 2\">", Case.Sensitive);
        CountOf("The reader leaks its handle.", fix).ShouldBe(1);
    }

    [NeedsGitFact]
    public async Task RunAsync_TwoDecisions_SendsTheOlderDecisionsWordsInTheThread()
    {
        // Only the nearest gate's answer travels as the person's answer. An older decision's words are
        // what the person said then, and reach later rounds inside the thread, once.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(7, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(8, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 })
            .WithStep(9, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 });

        run = await BeforeTheFixAsync(repository, run);
        run = await AnsweredAsync(repository, run, 4, "The first answer: keep the reader.");
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying("1. fixed"));
        run = await RanAsync(repository, run, 6, ScriptedAgent.Reviewing(
            AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:2 does not buffer. (again)"));
        run = await AnsweredAsync(repository, run, 7, "The second answer: one more try.");
        run = await RanAsync(repository, run, 8, ScriptedAgent.Saying("1. fixed"));

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        await RanAsync(repository, run, 9, reviewer);

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();
        var thread = prompt.IndexOf("<review-thread>", StringComparison.Ordinal);

        prompt.ShouldContain("<entry step=\"Decision after round 0: the person chose Continue with feedback\">", Case.Sensitive);
        CountOf("The first answer: keep the reader.", prompt).ShouldBe(1);
        (prompt.IndexOf("The first answer", StringComparison.Ordinal) > thread).ShouldBeTrue("the older decision's words are inside the thread");

        prompt.ShouldContain("<entry step=\"Decision after round 1: the person chose Continue with feedback\">", Case.Sensitive);
        CountOf("The second answer: one more try.", prompt).ShouldBe(1);
        (prompt.IndexOf("The second answer", StringComparison.Ordinal) < thread).ShouldBeTrue("the nearest decision's words travel as the person's answer, before the thread");
    }

    [NeedsGitFact]
    public async Task RunAsync_DecisionWithNoStoredChoice_NamesNoChoiceInTheThread()
    {
        // A decision sealed before its choice was written (#194) has none to read back, and the
        // reviewer must not be told the person chose Continue with feedback.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        run = await BeforeTheFixAsync(repository, run);
        run = await AnsweredAsync(repository, run, 4, "Keep the reader.", choice: null);
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying("1. fixed"));

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        await RanAsync(repository, run, 6, reviewer);

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("<entry step=\"Decision after round 0\">", Case.Sensitive);
        prompt.ShouldNotContain("Decision after round 0: the person chose", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterAFlaggedFix_SendsTheFlaggedFixInItsThread()
    {
        // A Fix that raised a flag and was answered with Continue with feedback is skipped when the
        // next Fix finds the review it answers, but what it said is not lost: it is in the thread,
        // beside the decision, and the review it skipped to is handed once, as the review.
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
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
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

        var prompt = fixer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
        prompt.ShouldContain("may I change the promised test?", Case.Sensitive);
        prompt.ShouldContain("<entry step=\"Decision after round 1: the person chose Continue with feedback\">", Case.Sensitive);
        prompt.ShouldNotContain("<entry step=\"Review, round 0 (the workflow's own)\">", Case.Sensitive);
        CountOf("src/Reader.cs:2 does not buffer.", prompt).ShouldBe(1);
        (prompt.IndexOf("<review-thread>", StringComparison.Ordinal)
                < prompt.IndexOf("<review>", StringComparison.Ordinal)).ShouldBeTrue("the thread sits before the review the fix answers");
    }

    [NeedsGitFact]
    public async Task RunAsync_ThreadEntryWithoutWords_SaysWhyAndLogsALostFile()
    {
        // Reading never blocks a step, and an entry is never presented as silence it was not. A
        // step that sealed no commit left no words; an agent's file missing from its commit is a
        // lost file, named and logged; a person who answered with nothing gave no words.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(7, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 })
            .WithStep(8, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 });

        run = await BeforeTheFixAsync(repository, run);
        run = await AnsweredAsync(repository, run, 4, "");
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying("1. fixed, said by the lost file"));
        run = await RanAsync(repository, run, 6, ScriptedAgent.Reviewing(
            AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. Said by the review that sealed nothing."));
        run = await RanAsync(repository, run, 7, ScriptedAgent.Saying("1. fixed"));
        run = run.WithStep(6, step => step with { Commit = null });

        var factory = new RecordingLoggerFactory();
        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");

        var reviewed = await new AgentStepRunnerBuilder(
            new TestAgentRegistry(reviewer),
            new CommitsThatLoseAFile(repository.Commits, StepFiles.PathOf(run, run.Steps[5].Id, run.Steps[5])))
            .WithLoggerFactory(factory)
            .Build()
            .RunAsync(run, 8, Brief);

        reviewed.Succeeded.ShouldBeTrue();

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("(The person gave no words.)", Case.Sensitive);
        prompt.ShouldContain("(Its words could not be read.)", Case.Sensitive);
        prompt.ShouldNotContain("said by the lost file", Case.Sensitive);
        prompt.ShouldContain("(This step left no words.)", Case.Sensitive);
        prompt.ShouldNotContain("Said by the review that sealed nothing.", Case.Sensitive);

        factory.EntriesOf<StepInstructions>().ShouldContain(entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("for the review thread"));
    }

    [NeedsGitFact]
    public async Task RunAsync_ThreadEntryThatCannotBeRead_SaysSoAndRunsWithoutIt()
    {
        // A read that fails outright, not one that comes back empty, still never blocks a step:
        // the decision's words are named as unreadable, logged, and the review runs on.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(7, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 })
            .WithStep(8, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 2 });

        run = await BeforeTheFixAsync(repository, run);
        run = await AnsweredAsync(repository, run, 4, "Keep the old reader.");
        run = await RanAsync(repository, run, 5, ScriptedAgent.Saying("1. fixed"));
        run = await RanAsync(repository, run, 6, ScriptedAgent.Reviewing(
            AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:3 still allocates."));
        run = await RanAsync(repository, run, 7, ScriptedAgent.Saying("1. fixed"));

        var factory = new RecordingLoggerFactory();
        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");

        var reviewed = await new AgentStepRunnerBuilder(
            new TestAgentRegistry(reviewer),
            new CommitsThatCannotReadAnswers(repository.Commits))
            .WithLoggerFactory(factory)
            .Build()
            .RunAsync(run, 8, Brief);

        reviewed.Succeeded.ShouldBeTrue();

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("Decision after round 0: the person chose Continue with feedback", Case.Sensitive);
        prompt.ShouldContain("(Its words could not be read.)", Case.Sensitive);
        prompt.ShouldNotContain("Keep the old reader.", Case.Sensitive);
        prompt.ShouldContain("src/Reader.cs:3 still allocates.", Case.Sensitive);

        factory.EntriesOf<StepInstructions>().ShouldContain(entry =>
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
        await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(reviewed, 4, Brief);

        fixer.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.Fix(
                Brief,
                "1. Buffer the reads.\nAssumptions: none",
                "Must fix:\n1. src/Reader.cs:2 does not buffer."));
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
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        var reviewed = await BeforeTheFixAsync(repository, run);
        var answer = "Keep going; the empty-file test can wait.";
        var decided = await AnsweredAsync(repository, reviewed, 4, answer);

        var fixer = ScriptedAgent.Saying("1. fixed\nAssumptions: none");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(decided, 5, Brief);

        fixer.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.Fix(
                Brief,
                "1. Buffer the reads.\nAssumptions: none",
                "Must fix:\n1. src/Reader.cs:2 does not buffer.",
                answer));

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(After(decided, (5, fixedResult)), 6, Brief);

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("<entry step=\"Decision after round 0: the person chose Continue with feedback\">", Case.Sensitive);
        prompt.ShouldContain("(Handed to you above, as the person's answer.)", Case.Sensitive);
        CountOf(answer, prompt).ShouldBe(1);
    }

    [NeedsGitFact]
    public async Task RunAsync_AfterAWordlessDecision_SendsTheFirstFixNoThread()
    {
        // Continue with feedback sent with no words leaves no answer to hand on, and the decision alone
        // says nothing the round-1 Fix needs: it is running, so the person continued. It keeps the
        // first round's prompt rather than a thread of one empty decision.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        var reviewed = await BeforeTheFixAsync(repository, run);
        var decided = await AnsweredAsync(repository, reviewed, 4, "");

        var fixer = ScriptedAgent.Saying("1. fixed\nAssumptions: none");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(decided, 5, Brief);

        fixer.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.Fix(
                Brief,
                "1. Buffer the reads.\nAssumptions: none",
                "Must fix:\n1. src/Reader.cs:2 does not buffer."));
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondLoop_StartsAThreadOfItsOwn()
    {
        // A Review the workflow wrote ends the walk back, so a second review loop down a list a
        // person wrote is not handed the first loop's rounds.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(6, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        var reviewed = await BeforeTheFixAsync(repository, run);

        var second = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. The second loop's finding.");
        var secondReview = await new AgentStepRunnerBuilder(new TestAgentRegistry(second), repository.Commits)
            .Build()
            .RunAsync(reviewed, 4, Brief);

        var fixer = ScriptedAgent.Saying("1. fixed");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(After(reviewed, (4, secondReview)), 5, Brief);

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(After(reviewed, (4, secondReview), (5, fixedResult)), 6, Brief);

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("<entry step=\"Review, round 0 (the workflow's own)\">", Case.Sensitive);
        prompt.ShouldContain("The second loop's finding.", Case.Sensitive);
        prompt.ShouldNotContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_EditAfterApprove_SendsThePersonsAnswerBesideThePlan()
    {
        // The card's own Done when: a Plan → Approve → Edit list, an answer that says something the
        // plan does not, and the edit's agent handed the person's words beside the plan rather than
        // in its place. Both are read out of the commits that sealed them.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        planned.Succeeded.ShouldBeTrue();

        var answer = "Do not buffer. The files are tiny; keep the old reader.";
        var approved = await AnsweredAsync(repository, After(run, (1, planned)), 2, answer);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(approved, 3, Brief);

        edited.Succeeded.ShouldBeTrue();

        var prompt = editor.Prompts.ShouldHaveSingleItem();

        prompt.ShouldBe(AgentPrompts.Edit(Brief, "1. Buffer the reads.\nAssumptions: none", answer));
        prompt.ShouldContain("1. Buffer the reads.", Case.Sensitive);
        prompt.ShouldContain(answer, Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_TwoGatesBefore_SendsOnlyTheNearestAnswer()
    {
        // The answer reaches every later agent step, not only the one directly after the gate, and
        // it is the nearest gate's alone: an older answer the person has since followed with
        // another is not their latest word, and stacking the two would leave the agent to choose.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);
        var first = await AnsweredAsync(repository, After(run, (1, planned)), 2, "The first answer.");

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(first, 3, Brief);
        var second = await AnsweredAsync(repository, After(first, (3, edited)), 4, "The second answer.");

        var reeditor = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done again.");
        var reedited = await new AgentStepRunnerBuilder(new TestAgentRegistry(reeditor), repository.Commits)
            .Build()
            .RunAsync(second, 5, Brief);

        reedited.Succeeded.ShouldBeTrue();

        var checker = ScriptedAgent.Checking(AgentStepRunnerBuilder.Buttons, "PASS", "dotnet test");
        var checkedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(checker), repository.Commits)
            .Build()
            .RunAsync(After(second, (5, reedited)), 6, Brief);

        checkedResult.Succeeded.ShouldBeTrue();

        var prompt = checker.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("The second answer.", Case.Sensitive);
        prompt.ShouldNotContain("The first answer.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_WordlessAccept_KeepsTheEarlierGatesAnswer()
    {
        // A review-loop Accept sent with no words says only that the run carries on, so the step
        // after it keeps the earlier gate's answer rather than being handed a silence in place of
        // what the person said.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await AnsweredAsync(repository, run, 2, "Keep the old reader.");
        run = await RanAsync(repository, run, 3, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done."));
        run = await AnsweredAsync(repository, run, 5, "", choice: DecideAnswer.ContinueWithoutResolution);

        var checker = ScriptedAgent.Checking(AgentStepRunnerBuilder.Buttons, "PASS", "dotnet test");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(checker), repository.Commits)
            .Build()
            .RunAsync(run, 6, Brief);

        var prompt = checker.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("Keep the old reader.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_WordlessContinueWithFeedback_KeepsItAsTheLatestWord()
    {
        // Only an Accept with no words is skipped. A Continue with feedback is the person choosing
        // the loop, so even with nothing written it is their latest word, and the step after it is
        // not handed the earlier gate's answer.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await AnsweredAsync(repository, run, 2, "Keep the old reader.");
        run = await RanAsync(repository, run, 3, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done."));
        run = await AnsweredAsync(repository, run, 5, "", choice: DecideAnswer.ContinueWithFeedback);

        var checker = ScriptedAgent.Checking(AgentStepRunnerBuilder.Buttons, "PASS", "dotnet test");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(checker), repository.Commits)
            .Build()
            .RunAsync(run, 6, Brief);

        var prompt = checker.Prompts.ShouldHaveSingleItem();

        prompt.ShouldNotContain("Keep the old reader.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterReviewWithAGateBefore_SendsTheAnswer()
    {
        // PromptAsync builds a Fix after a Review in a return of its own, so the answer has to be
        // passed there too. This is the review loop's Decide: a gate between a Review and
        // its Fix.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        var reviewed = await BeforeTheFixAsync(repository, run);
        var answer = "Leave finding 1; the files are tiny.";
        var decided = await AnsweredAsync(repository, reviewed, 4, answer);

        var fixer = ScriptedAgent.Saying("1. not fixed: the person said to leave it.\nAssumptions: none");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(decided, 5, Brief);

        fixer.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.Fix(
                Brief,
                "1. Buffer the reads.\nAssumptions: none",
                "Must fix:\n1. src/Reader.cs:2 does not buffer.",
                answer));
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterAConflictJudgeDecision_SendsTheAnswer()
    {
        // The words given at a judge's decision reach the agent step after it, as a loop decision's do.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(4, step => step with { Origin = RunStepOrigin.ConflictJudge });

        var reviewed = await BeforeTheFixAsync(repository, run);
        var answer = "Carry on with the reader as it is.";
        var decided = await AnsweredAsync(repository, reviewed, 4, answer);

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(decided, 5, Brief);

        fixer.Prompts.ShouldHaveSingleItem().ShouldContain(answer, Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterAPauseAskedTwice_SendsTheWordsOfEveryAskingOldestFirstAndOnce()
    {
        // The first answer settled the questions the judge did not press, so a pause asked again
        // hands on the words at every asking of it, each under its pause, and the review loop's
        // thread does not repeat the first pause's.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Approve(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 })
            .WithStep(5, step => step with
            {
                Origin = RunStepOrigin.ConflictJudge,
                Concerns = [new PauseConcern { Id = "5.1", Kind = PauseConcernKind.JudgeQuestion, Sentence = "Why?" }],
            })
            .WithStep(6, step => step with
            {
                Origin = RunStepOrigin.ConflictJudge,
                Concerns = [new PauseConcern { Id = "5.1", Kind = PauseConcernKind.JudgeQuestion, Sentence = "Why?" }],
            })
            .WithStep(7, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        var reviewed = await BeforeTheFixAsync(repository, run);
        var first = await AnsweredAsync(repository, reviewed, 4, "First words.");
        var second = await AnsweredAsync(repository, first, 5, "Second words.");
        var third = await AnsweredAsync(repository, second, 6, "Third words.");

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(third, 7, Brief);

        var prompt = fixer.Prompts.ShouldHaveSingleItem().Replace("\r\n", "\n");

        prompt.ShouldContain(
            "Pause 5:\nFirst words.\n\nPause 6, asked again:\nSecond words.\n\nPause 7, asked again:\nThird words.",
            Case.Sensitive);
        prompt.Split("First words.").Length.ShouldBe(2);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterAPauseNotAskedAgain_SendsItsWordsUnlabelled()
    {
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(4, step => step with { Origin = RunStepOrigin.ConflictJudge });

        var reviewed = await BeforeTheFixAsync(repository, run);
        var decided = await AnsweredAsync(repository, reviewed, 4, "Only words.");

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(decided, 5, Brief);

        var prompt = fixer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("Only words.", Case.Sensitive);
        prompt.ShouldNotContain("Pause 5", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterAPauseCarryingOnlyHeldFiles_SendsTheAnswer()
    {
        // The words given at a pause carrying only held files reach the agent step after it.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(4, step => step with
            {
                Origin = RunStepOrigin.LockedFiles,
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = $"{step.Id}.1",
                        Kind = PauseConcernKind.LockedFiles,
                        Sentence = "`CLAUDE.md` differs from the version you last allowed.",
                        File = "CLAUDE.md",
                    },
                ],
            });

        var reviewed = await BeforeTheFixAsync(repository, run);
        var answer = "Keep the reading of the rules as it is.";
        var decided = await AnsweredAsync(repository, reviewed, 4, answer);

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(decided, 5, Brief);

        fixer.Prompts.ShouldHaveSingleItem().ShouldContain(answer, Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterAWordlessPauseCarryingOnlyHeldFiles_SendsTheDecisionsWordsBeforeIt()
    {
        // A held file asked again directly after a loop's decision, answered with no words, says
        // nothing about the work: the Fix still gets the words given at the loop's decision.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop })
            .WithStep(5, step => step with
            {
                Origin = RunStepOrigin.LockedFiles,
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "5.1",
                        Kind = PauseConcernKind.LockedFiles,
                        Sentence = "`CLAUDE.md` differs from the version you last allowed.",
                        File = "CLAUDE.md",
                    },
                ],
            });

        var reviewed = await BeforeTheFixAsync(repository, run);
        var answer = "Buffer the reads in one place.";
        var decided = await AnsweredAsync(repository, reviewed, 4, answer);
        var askedAgain = await AnsweredAsync(repository, decided, 5, "");

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Done.");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(askedAgain, 6, Brief);

        fixer.Prompts.ShouldHaveSingleItem().ShouldContain(answer, Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterAConflictJudgeDecision_KeepsTheReviewsThread()
    {
        // A judge's pause outside the review loop does not cut the thread its next Fix is handed:
        // the round-2 Fix still reads the workflow's review and the round-1 Fix, which only the
        // thread carries (the review it answers is handed on its own).
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Approve(),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 2),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(6, step => step with { Origin = RunStepOrigin.ConflictJudge });

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done."));
        run = await RanAsync(repository, run, 3, ScriptedAgent.Reviewing(
            AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:2 does not buffer.\n2. No test for empty files."));
        run = await RanAsync(repository, run, 4, ScriptedAgent.Saying(
            "1. fixed\n2. not fixed: an empty file never reaches the reader."));
        run = await RanAsync(repository, run, 5, ScriptedAgent.Reviewing(
            AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. The reader leaks its handle."));
        run = await AnsweredAsync(repository, run, 6, "");

        var fixer = ScriptedAgent.Saying("1. fixed");
        await RanAsync(repository, run, 7, fixer);

        var fix = fixer.Prompts.ShouldHaveSingleItem();

        fix.ShouldContain("<entry step=\"Review, round 0 (the workflow's own)\">", Case.Sensitive);
        fix.ShouldContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
        fix.ShouldContain("an empty file never reaches the reader.", Case.Sensitive);
        fix.ShouldNotContain("Decision after round", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewWithAGateBefore_SendsTheAnswer()
    {
        // A Review is built in a return of its own as well.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Approve(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 2, Brief);

        var answer = "Unbuffered is what I asked for.";
        var approved = await AnsweredAsync(repository, After(run, (1, planned), (2, edited)), 3, answer);

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(approved, 4, Brief);

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        prompt.Replace("\r\n", "\n").ShouldContain($"<person-answer>\n{answer}\n</person-answer>", Case.Sensitive);
        prompt.ShouldContain("judge the change against the person's answer", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterCheckWithAGateBefore_SendsTheAnswerAsContext()
    {
        // The Check loop's Fix is the third return of its own. It is handed the answer given at a
        // gate before the Edit, as context only, since nobody reviews what it changes.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var answer = "Also rename the reader.";
        var approved = await AnsweredAsync(repository, After(run, (1, planned)), 2, answer);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(approved, 3, Brief);

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        var reviewed = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(After(approved, (3, edited)), 4, Brief);

        var checkReply = "FAIL\nReaderTests fails.";
        var checker = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons, "FAIL", checkReply, failures: ["ReaderTests fails."]);
        var checkedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(checker), repository.Commits)
            .Build()
            .RunAsync(After(approved, (3, edited), (4, reviewed)), 5, Brief);

        var beforeFix = After(approved, (3, edited), (4, reviewed), (5, checkedResult));
        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "Fixed the test.");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits).Build().RunAsync(
            beforeFix, 6, Brief);

        var prompt = fixer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldBe(AgentPrompts.FixAfterCheck(
            Brief, checkReply, answer, FindingsLedger.ForStep(beforeFix, 6)));
        prompt.ShouldContain("It does not widen what this step may change", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_AnswerCannotBeRead_LogsAndRunsWithoutIt()
    {
        // Reading never blocks a step. An answer that cannot be read is a warning in the log, and
        // the step runs on the plan alone rather than failing over words it was only being handed.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);
        var approved = await AnsweredAsync(repository, After(run, (1, planned)), 2, "Keep the old reader.");

        var factory = new RecordingLoggerFactory();
        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");

        var runner = new AgentStepRunnerBuilder(
            new TestAgentRegistry(editor),
            new CommitsThatCannotReadAnswers(repository.Commits))
            .WithLoggerFactory(factory)
            .Build();

        var edited = await runner.RunAsync(approved, 3, Brief);

        edited.Succeeded.ShouldBeTrue();
        editor.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.Edit(Brief, "1. Buffer the reads.\nAssumptions: none"));

        factory.EntriesOf<StepInstructions>().ShouldContain(entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("could not read the answer"));
    }

    [NeedsGitFact]
    public async Task RunAsync_ReviewInTheLoop_IsHandedTheOpenFindingsWithTheirIds()
    {
        using var repository = await TempRepository.NewAsync();

        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 0),
                StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();
        run = run.WithStep(0, step => step with { Findings = Reported(Report("R0-1")) });

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("<open-findings>", Case.Sensitive);
        prompt.ShouldContain("R0-1", Case.Sensitive);
        prompt.ShouldContain("yours-to-answer", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAnsweringAReview_IsHandedTheOpenFindings()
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
        before = before.WithStep(3, step => step with { Findings = Reported(Report("R0-1")) });

        var fixer = ScriptedAgent.Saying("Nothing to fix.");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(before, 4, Brief);

        fixedResult.Succeeded.ShouldBeTrue(fixedResult.Detail);

        var prompt = fixer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("<open-findings>", Case.Sensitive);
        prompt.ShouldContain("R0-1", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_NothingOpen_HandsNoFindingsBlock()
    {
        using var repository = await TempRepository.NewAsync();

        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1))
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 0, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);
        reviewer.Prompts.ShouldHaveSingleItem().ShouldNotContain("<open-findings>", Case.Sensitive);
    }

    /// <summary>
    /// A run whose workflow Review at 3 is followed by the review loop's steps, alternating Fix and
    /// Review from 4, each with the origin and round given, then Check and Land.
    /// </summary>
    /// <remarks>
    /// The builders state one step at a time, and this expands a caller's <c>params</c> loop into an
    /// alternating Fix and Review list, which they cannot.
    /// </remarks>
    private static Run RunWithALoop(
        string? directory,
        string? baseCommit,
        params (RunStepOrigin Origin, int Round)[] loop)
    {
        var steps = new List<StepBuilder>
        {
            StepBuilder.Prepare(), StepBuilder.Plan(), StepBuilder.Edit(), StepBuilder.Review(),
        };

        steps.AddRange(loop.Select((entry, index) =>
            (index % 2 == 0 ? StepBuilder.Edit() : StepBuilder.Review()).InsertedBy(entry.Origin, entry.Round)));
        steps.Add(StepBuilder.Check());
        steps.Add(StepBuilder.Land());

        return RunBuilder.WithSteps([.. steps])
            .InDirectory(directory)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();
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
}
