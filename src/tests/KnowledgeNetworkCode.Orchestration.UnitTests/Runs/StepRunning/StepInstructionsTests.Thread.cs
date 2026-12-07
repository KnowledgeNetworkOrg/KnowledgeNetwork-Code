using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>
/// The thread a later round is handed: which earlier steps are in it, how each is labelled, and
/// what is said when one left no words or could not be read.
/// </summary>
public sealed partial class StepInstructionsTests
{
    [Fact]
    public async Task PromptAsync_FirstReview_DoesNotSendAnEarlierReview()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.");

        var prompt = await scenario.PromptAsync(3);

        prompt.ShouldNotContain("<review-thread>", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_AdjacentReviews_DoesNotRepeatTheStepBeforeIt()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Review(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, ReviewWords);

        var prompt = await scenario.PromptAsync(4);

        prompt.ShouldContain("<previous-step>", Case.Sensitive);
        prompt.ShouldContain(ReviewWords, Case.Sensitive);
        prompt.ShouldNotContain("<review-thread>", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_ReviewOfTheBlock_IsHandedTheEditsWordsAndNotTheChecks()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
            StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews).AllowingFixes(5),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Buffered the reads.")
            .Sealed(3, "The checks passed.");

        var prompt = await scenario.PromptAsync(4);

        prompt.ShouldContain("Buffered the reads.", Case.Sensitive);
        prompt.ShouldNotContain("The checks passed.", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_ReviewAloneAfterTestFixes_SendsTheChecksAndFixesInItsThread()
    {
        var run = Build(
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
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Buffered the reads.")
            .Sealed(3, "The first checks passed.")
            .Sealed(4, ReviewWords)
            .Sealed(5, "1. fixed")
            .Sealed(6, "Must fix: none.")
            .Sealed(7, "The reader test fails.")
            .Sealed(8, "Fixed the reader test.")
            .Sealed(9, "The last checks passed.");

        var prompt = await scenario.PromptAsync(10);

        prompt.ShouldContain("Fixed the reader test.", Case.Sensitive);
        prompt.ShouldContain("<entry step=\"Check, round 1\">", Case.Sensitive);
        prompt.ShouldContain("<entry step=\"Check, round 2\">", Case.Sensitive);
        prompt.ShouldContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_ThirdRound_SendsEveryEarlierRound()
    {
        var run = RunWithALoop(
            (RunStepOrigin.ReviewLoop, 1),
            (RunStepOrigin.ReviewLoop, 1),
            (RunStepOrigin.ReviewLoop, 2),
            (RunStepOrigin.ReviewLoop, 2),
            (RunStepOrigin.ReviewLoop, 3),
            (RunStepOrigin.ReviewLoop, 3));

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, "Must fix:\n1. src/Reader.cs:2 does not buffer.\n2. No test for empty files.")
            .Sealed(4, "1. fixed\n2. not fixed: an empty file never reaches the reader.")
            .Sealed(5, "Must fix:\n1. No test for empty files. (again)")
            .Sealed(6, "1. not fixed: still unreachable.")
            .Sealed(7, "Must fix:\n1. The reader leaks its handle.")
            .Sealed(8, "1. fixed");

        var review = await scenario.PromptAsync(9);

        review.ShouldContain("<entry step=\"Review, round 0 (the workflow's own)\">", Case.Sensitive);
        review.ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
        review.ShouldContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
        CountOf("an empty file never reaches the reader.", review).ShouldBe(1);
        review.ShouldContain("<entry step=\"Review, round 1\">", Case.Sensitive);
        review.ShouldContain("<entry step=\"Fix, round 2\">", Case.Sensitive);
        review.ShouldContain("<entry step=\"Review, round 2\">", Case.Sensitive);
        review.ShouldNotContain("<entry step=\"Fix, round 3\">", Case.Sensitive);

        var fix = await scenario.PromptAsync(8);

        fix.ShouldContain("<entry step=\"Review, round 0 (the workflow's own)\">", Case.Sensitive);
        fix.ShouldContain("an empty file never reaches the reader.", Case.Sensitive);
        fix.ShouldContain("<entry step=\"Fix, round 2\">", Case.Sensitive);
        fix.ShouldNotContain("<entry step=\"Review, round 2\">", Case.Sensitive);
        CountOf("The reader leaks its handle.", fix).ShouldBe(1);
    }

    [Fact]
    public async Task PromptAsync_TwoDecisions_SendsTheOlderDecisionsWordsInTheThread()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ReviewLoop, 0),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 2),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 2),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, ReviewWords)
            .Sealed(4, "The first answer: keep the reader.")
            .Sealed(5, "1. fixed")
            .Sealed(6, "Must fix:\n1. src/Reader.cs:2 does not buffer. (again)")
            .Sealed(7, "The second answer: one more try.")
            .Sealed(8, "1. fixed")
            .Decided(4, DecideAnswer.ContinueWithFeedback)
            .Decided(7, DecideAnswer.ContinueWithFeedback);

        var prompt = await scenario.PromptAsync(9);
        var thread = prompt.IndexOf("<review-thread>", StringComparison.Ordinal);

        prompt.ShouldContain(
            "<entry step=\"Decision after round 0: the person chose Continue with feedback\">",
            Case.Sensitive);
        CountOf("The first answer: keep the reader.", prompt).ShouldBe(1);
        (prompt.IndexOf("The first answer", StringComparison.Ordinal) > thread)
            .ShouldBeTrue("the older decision's words are inside the thread");

        prompt.ShouldContain(
            "<entry step=\"Decision after round 1: the person chose Continue with feedback\">",
            Case.Sensitive);
        CountOf("The second answer: one more try.", prompt).ShouldBe(1);
        prompt.ShouldContain("(Handed to you above, as the person's answer.)", Case.Sensitive);
        (prompt.IndexOf("The second answer", StringComparison.Ordinal) < thread)
            .ShouldBeTrue("the nearest decision's words travel as the person's answer, before the thread");
    }

    [Fact]
    public async Task PromptAsync_DecisionWithNoStoredChoice_NamesNoChoiceInTheThread()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ReviewLoop, 0),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, ReviewWords)
            .Sealed(4, "Keep the reader.")
            .Sealed(5, "1. fixed");

        var prompt = await scenario.PromptAsync(6);

        prompt.ShouldContain("<entry step=\"Decision after round 0\">", Case.Sensitive);
        prompt.ShouldNotContain("Decision after round 0: the person chose", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_DecisionContinueWithoutResolution_NamesThatChoiceInTheThread()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ReviewLoop, 0),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, ReviewWords)
            .Sealed(4, "Stop here; the cards that follow cover the rest.")
            .Sealed(5, "1. fixed")
            .Decided(4, DecideAnswer.ContinueWithoutResolution);

        var prompt = await scenario.PromptAsync(6);

        prompt.ShouldContain(
            "<entry step=\"Decision after round 0: the person chose Continue without resolution\">",
            Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_SecondReviewerInTheThread_IsLabelledAsTheSecondReviewer()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 2),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 2),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, ReviewWords)
            .Sealed(4, "1. fixed")
            .Sealed(5, "Must fix: none.")
            .Sealed(6, "1. fixed");

        var prompt = await scenario.PromptAsync(7);

        prompt.ShouldContain("<entry step=\"Review (second reviewer), round 1\">", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_FixAfterAFlaggedFix_SendsTheFlaggedFixInItsThread()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 2),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 2),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, ReviewWords)
            .Sealed(4, "FLAG: test-contract: may I change the promised test?")
            .Sealed(5, "Leave the test alone.")
            .Decided(5, DecideAnswer.ContinueWithFeedback);

        var prompt = await scenario.PromptAsync(6);

        prompt.ShouldContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
        prompt.ShouldContain("may I change the promised test?", Case.Sensitive);
        prompt.ShouldContain(
            "<entry step=\"Decision after round 1: the person chose Continue with feedback\">",
            Case.Sensitive);
        prompt.ShouldNotContain("<entry step=\"Review, round 0 (the workflow's own)\">", Case.Sensitive);
        CountOf("src/Reader.cs:2 does not buffer.", prompt).ShouldBe(1);
        (prompt.IndexOf("<review-thread>", StringComparison.Ordinal)
                < prompt.IndexOf("<review>", StringComparison.Ordinal))
            .ShouldBeTrue("the thread sits before the review the fix answers");
    }

    [Fact]
    public async Task PromptAsync_AfterAWordlessDecision_SendsTheFirstFixNoThread()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ReviewLoop, 0),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, ReviewWords)
            .Sealed(4, "")
            .Decided(4, DecideAnswer.ContinueWithFeedback);

        var prompt = await scenario.PromptAsync(5);

        prompt.ShouldBe(AgentPrompts.Fix(Brief, PlanWords, ReviewWords));
        prompt.ShouldNotContain("<review-thread>", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_SecondLoop_StartsAThreadOfItsOwn()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Review(),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, ReviewWords)
            .Sealed(4, "Must fix:\n1. The second loop's finding.")
            .Sealed(5, "1. fixed");

        var prompt = await scenario.PromptAsync(6);

        prompt.ShouldContain("<entry step=\"Review, round 0 (the workflow's own)\">", Case.Sensitive);
        prompt.ShouldContain("The second loop's finding.", Case.Sensitive);
        prompt.ShouldNotContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
    }

    [Theory]
    [InlineData(RunStepOrigin.ConflictJudge)]
    [InlineData(RunStepOrigin.LockedFiles)]
    [InlineData(RunStepOrigin.OutsideCard)]
    public async Task PromptAsync_PauseOutsideTheLoop_IsLeftOutOfTheThread(RunStepOrigin origin)
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Approve().InsertedBy(origin),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 2),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, "Must fix:\n1. src/Reader.cs:2 does not buffer.\n2. No test for empty files.")
            .Sealed(4, "1. fixed\n2. not fixed: an empty file never reaches the reader.")
            .Sealed(5, "Must fix:\n1. The reader leaks its handle.")
            .Sealed(6, "");

        var prompt = await scenario.PromptAsync(7);

        prompt.ShouldContain("<entry step=\"Review, round 0 (the workflow's own)\">", Case.Sensitive);
        prompt.ShouldContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
        prompt.ShouldContain("an empty file never reaches the reader.", Case.Sensitive);
        prompt.ShouldNotContain("Decision after round", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_ThreadEntryWithoutWords_SaysWhyAndLogsALostFile()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ReviewLoop, 0),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 2),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 2),
            StepBuilder.Check(),
            StepBuilder.Land());

        var logger = new RecordingLogger<StepInstructions>();
        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, ReviewWords)
            .Sealed(4, "")
            .LostFile(5)
            .Sealed(6, "Must fix:\n1. Said by the review that sealed nothing.")
            .Sealed(7, "1. fixed")
            .WithoutCommit(6)
            .Decided(4, DecideAnswer.ContinueWithFeedback);

        var prompt = await scenario.PromptAsync(8, logger);

        prompt.ShouldContain("(The person gave no words.)", Case.Sensitive);
        prompt.ShouldContain("(Its words could not be read.)", Case.Sensitive);
        prompt.ShouldContain("(This step left no words.)", Case.Sensitive);
        prompt.ShouldNotContain("Said by the review that sealed nothing.", Case.Sensitive);

        logger.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Warning
            && entry.Message.Contains("for the review thread"));
    }

    [Fact]
    public async Task PromptAsync_ThreadEntryThatCannotBeRead_SaysSoAndRunsWithoutIt()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ReviewLoop, 0),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 2),
            StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 2),
            StepBuilder.Check(),
            StepBuilder.Land());

        var logger = new RecordingLogger<StepInstructions>();
        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, ReviewWords)
            .Unreadable(4)
            .Sealed(5, "1. fixed")
            .Sealed(6, "Must fix:\n1. src/Reader.cs:3 still allocates.")
            .Decided(4, DecideAnswer.ContinueWithFeedback);

        var prompt = await scenario.PromptAsync(7, logger);

        prompt.ShouldContain(
            "Decision after round 0: the person chose Continue with feedback",
            Case.Sensitive);
        prompt.ShouldContain("(Its words could not be read.)", Case.Sensitive);
        prompt.ShouldContain("src/Reader.cs:3 still allocates.", Case.Sensitive);

        logger.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Warning
            && entry.Message.Contains("for the review thread"));
    }

    /// <summary>
    /// A run whose workflow Review at 3 is followed by the review loop's steps, alternating Fix and
    /// Review from 4, each with the origin and round given, then Check and Land.
    /// </summary>
    private static Run RunWithALoop(params (RunStepOrigin Origin, int Round)[] loop)
    {
        var steps = new List<StepBuilder>
        {
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
        };

        steps.AddRange(loop.Select((entry, index) =>
            (index % 2 == 0 ? StepBuilder.Edit() : StepBuilder.Review()).InsertedBy(entry.Origin, entry.Round)));
        steps.Add(StepBuilder.Check());
        steps.Add(StepBuilder.Land());

        return Build([.. steps]);
    }
}
