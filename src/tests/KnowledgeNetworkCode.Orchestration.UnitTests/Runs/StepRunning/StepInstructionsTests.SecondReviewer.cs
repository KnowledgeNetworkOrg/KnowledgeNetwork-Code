using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>
/// What a reviewer of the review block and the Fix after its round are handed: the Fixes since the
/// block's reviews last ran, the partner stepped over, and the second reviewer's summary instead of
/// the thread.
/// </summary>
public sealed partial class StepInstructionsTests
{
    private const string JourneyWords = "JOURNEY-WORDS: the reviewer's own account of this round.";

    private const string SecondWords = "SECOND-WORDS: the second reviewer's own account of this round.";

    private const string EarlierReviewWords = "Earlier round's review words.";

    private const string FixWords = "Fix words: buffered the reads.";

    private const string EditWords = "Changed the reader.";

    private const string FixOneWords = "FIX-1-WORDS: made the tests pass.";

    private const string FixTwoWords = "FIX-2-WORDS: made the tests pass.";

    private static StepBuilder InTheReviews(StepBuilder step) =>
        step.InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews);

    /// <summary>
    /// The journey reviewer's clean review, the Fix that answered the round before it and the second
    /// reviewer next, so the second reviewer is at 6 and the Fix after both at 7.
    /// </summary>
    private static Run JourneyRun(bool raisesAFinding = false)
    {
        var run = Build(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                InTheReviews(StepBuilder.Review()),
                InTheReviews(StepBuilder.Edit()).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
                InTheReviews(StepBuilder.Edit()).InsertedBy(RunStepOrigin.ReviewLoop, 2),
                StepBuilder.Land())
            .WithStep(3, step => step with { Findings = Reported("R0-1") })
            .WithStep(4, step => step with
            {
                Findings = new StepFindings
                {
                    Answers =
                    [
                        new FindingAnswer
                        {
                            Id = "R0-1",
                            Answer = FindingAnswerKind.Fixed,
                            Because = "buffered the reads in src/Reader.cs:2",
                        },
                    ],
                },
            });

        if (!raisesAFinding)
        {
            return run;
        }

        var reported = Reported("R1-2");

        return run.WithStep(5, step => step with
        {
            Findings = new StepFindings
            {
                Reports = reported.Reports,
                Answers =
                [
                    new FindingAnswer
                    {
                        Id = "R0-1",
                        Answer = FindingAnswerKind.Fixed,
                        Because = "the partner checked it",
                    },
                ],
            },
        });
    }

    /// <summary>A plan, a change and one clean review, so the second reviewer is next at 4.</summary>
    private static Run CleanReviewWithNoFix() =>
        Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            InTheReviews(StepBuilder.Review()),
            InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
            StepBuilder.Land());

    /// <summary>A plan, a change, <paramref name="fixes"/> test Fixes and the reviewer of the block after them.</summary>
    private static Run BlockReviewAfterTestFixes(int fixes)
    {
        var steps = new List<StepBuilder>
        {
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
        };

        for (var round = 1; round <= fixes; round++)
        {
            steps.Add(StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests)
                .InsertedBy(RunStepOrigin.ReviewLoop, round));
        }

        steps.Add(InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, fixes));
        steps.Add(StepBuilder.Land());

        return Build([.. steps]);
    }

    /// <summary>Two test Fixes and both reviewers of the round after them, the journey reviewer at 5.</summary>
    private static Run BothReviewersAfterTwoTestFixes() =>
        Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests)
                .InsertedBy(RunStepOrigin.ReviewLoop, 2),
            InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 2),
            InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 2).AsReviewer(ReviewerRole.Second),
            StepBuilder.Land());

    private static string PreviousStepOf(string prompt)
    {
        var start = prompt.IndexOf("<previous-step>", StringComparison.Ordinal);
        var end = prompt.IndexOf("</previous-step>", StringComparison.Ordinal);

        (start >= 0 && end > start).ShouldBeTrue("the prompt has no previous step");

        return prompt[start..end];
    }

    [Theory]
    [InlineData("First review after two test fixes", 5, new[] { 3, 4 })]
    [InlineData("Second reviewer whose partner ran", 7, new[] { 5 })]
    [InlineData("A step that is not a review of the block", 3, new int[0])]
    public void FixesSinceReviews_ReviewsOfTheBlock_ReturnsTheFixesSinceTheBlocksReviews(
        string scenario,
        int position,
        int[] expected)
    {
        var run = FixesSinceReviewsRunFor(scenario);

        StepInstructions.FixesSinceReviews(run, position)
            .Select(fix => fix.Position)
            .ShouldBe(expected);
    }

    private static Run FixesSinceReviewsRunFor(string scenario) => scenario switch
    {
        "First review after two test fixes" => BlockReviewAfterTestFixes(2),

        // The partner's Review sits between the second reviewer and the Fix, so the walk steps over it.
        "Second reviewer whose partner ran" => Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 1),
            InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
            InTheReviews(StepBuilder.Edit()).InsertedBy(RunStepOrigin.ReviewLoop, 2),
            InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 2),
            InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 2).AsReviewer(ReviewerRole.Second),
            StepBuilder.Land()),

        "A step that is not a review of the block" => BlockReviewAfterTestFixes(2),

        _ => throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "No run for that scenario."),
    };

    [Fact]
    public async Task PromptAsync_SecondReviewer_IsHandedTheSummaryOfTheHistory()
    {
        var run = JourneyRun(raisesAFinding: true);

        var scenario = new Scenario(run)
            .Diff("diff --git a/src/Buffer.cs b/src/Buffer.cs\n+two")
            .Sealed(1, PlanWords)
            .Sealed(3, EarlierReviewWords)
            .Sealed(4, FixWords)
            .Sealed(5, JourneyWords);

        var prompt = await scenario.PromptAsync(6);

        // The card, the plan and the change.
        prompt.ShouldContain(Brief.Body, Case.Sensitive);
        prompt.ShouldContain(PlanWords, Case.Sensitive);
        prompt.ShouldContain("src/Buffer.cs", Case.Sensitive);
        prompt.ShouldContain("+two", Case.Sensitive);

        // The earlier finding with its status and answer: the Fix's claim, not the partner's FIXED.
        prompt.ShouldContain(
            "<finding id=\"R0-1\" bucket=\"MUST_FIX\" raised-by=\"the reviewer, round 0\" status=\"claimed fixed\">",
            Case.Sensitive);
        prompt.ShouldContain("answer: fixed: buffered the reads in src/Reader.cs:2", Case.Sensitive);

        // Nothing its partner said in this round: not the finding it raised, nor its words.
        prompt.ShouldNotContain("R1-2", Case.Sensitive);
        prompt.ShouldNotContain(JourneyWords, Case.Sensitive);

        // No thread of earlier replies, and so no instruction to mark a repeat.
        prompt.ShouldNotContain("<review-thread>", Case.Sensitive);
        prompt.ShouldNotContain("(again)", Case.Sensitive);

        prompt.ShouldContain("Check every answer against the new code, never against the reply", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_SecondReviewerInASignOffRound_IsHandedTheLastFixAndNotItsPartnersWords()
    {
        var run = JourneyRun();

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, EarlierReviewWords)
            .Sealed(4, FixWords)
            .Sealed(5, JourneyWords);

        var previous = PreviousStepOf(await scenario.PromptAsync(6));

        previous.ShouldContain(FixWords, Case.Sensitive);
        previous.ShouldNotContain(JourneyWords, Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_SecondReviewerWithNoFixBeforeIt_IsHandedTheEditAndNotItsPartnersWords()
    {
        var run = CleanReviewWithNoFix();

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, EditWords)
            .Sealed(3, JourneyWords);

        var prompt = await scenario.PromptAsync(4);
        var previous = PreviousStepOf(prompt);

        previous.ShouldContain(EditWords, Case.Sensitive);
        prompt.ShouldNotContain(JourneyWords, Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_JourneyReviewerAfterAReviewRound_IsHandedThatRoundsFixAsItAlwaysWas()
    {
        var run = JourneyRun();

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, EarlierReviewWords)
            .Sealed(4, FixWords);

        var previous = PreviousStepOf(await scenario.PromptAsync(5));

        previous.ShouldContain(FixWords, Case.Sensitive);
        previous.ShouldNotContain("<entry step=", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_BlockReviewAfterTwoTestFixes_IsHandedBothOldestFirstAndNeitherInTheThread()
    {
        var run = BlockReviewAfterTestFixes(2);

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, EditWords)
            .Sealed(3, FixOneWords)
            .Sealed(4, FixTwoWords);

        var prompt = await scenario.PromptAsync(5);
        var previous = PreviousStepOf(prompt);

        var first = previous.IndexOf(FixOneWords, StringComparison.Ordinal);
        var second = previous.IndexOf(FixTwoWords, StringComparison.Ordinal);

        (first >= 0 && first < second).ShouldBeTrue("both Fixes are handed, the older first");
        previous.ShouldContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
        previous.ShouldContain("<entry step=\"Fix, round 2\">", Case.Sensitive);

        // Handed once, as the previous step, and not again as an earlier round of the thread.
        CountOf(FixOneWords, prompt).ShouldBe(1);
        CountOf(FixTwoWords, prompt).ShouldBe(1);
        prompt.ShouldNotContain("<review-thread>", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_BlockReviewAfterTwoLongTestFixes_IsHandedPartOfEachNotOnlyTheOlder()
    {
        var run = BlockReviewAfterTestFixes(2);

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, EditWords)
            .Sealed(3, FixOneWords + new string('x', 25_000))
            .Sealed(4, FixTwoWords + new string('x', 25_000));

        var previous = PreviousStepOf(await scenario.PromptAsync(5));

        previous.ShouldContain(FixOneWords, Case.Sensitive);
        previous.ShouldContain(FixTwoWords, Case.Sensitive);
        CountOf("</entry>", previous).ShouldBe(2);
    }

    [Fact]
    public async Task PromptAsync_BlockReviewAfterTwoFixesThatFitTogether_CutsNeither()
    {
        var run = BlockReviewAfterTestFixes(2);

        // The second is longer than half the limit, but the two fit together.
        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, EditWords)
            .Sealed(3, FixOneWords + new string('x', 5_000) + "END-OF-FIX")
            .Sealed(4, FixTwoWords + new string('x', 14_000) + "END-OF-FIX");

        var previous = PreviousStepOf(await scenario.PromptAsync(5));

        CountOf("END-OF-FIX", previous).ShouldBe(2);
        previous.ShouldNotContain("(...truncated)", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_BlockReviewAfterOneTestFix_IsHandedItsWordsAsTheyAre()
    {
        var run = BlockReviewAfterTestFixes(1);

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, EditWords)
            .Sealed(3, FixOneWords);

        var prompt = await scenario.PromptAsync(4);

        PreviousStepOf(prompt).ShouldContain(FixOneWords, Case.Sensitive);
        prompt.ShouldNotContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
        CountOf(FixOneWords, prompt).ShouldBe(1);
    }

    [Fact]
    public async Task PromptAsync_BothReviewersOfARoundAfterTwoFixes_AreHandedBothFixesAndNeitherTheOthersWords()
    {
        var run = BothReviewersAfterTwoTestFixes();

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, FixOneWords)
            .Sealed(4, FixTwoWords)
            .Sealed(5, JourneyWords)
            .Sealed(6, SecondWords);

        var prompts = new[] { await scenario.PromptAsync(5), await scenario.PromptAsync(6) };

        foreach (var prompt in prompts)
        {
            var previous = PreviousStepOf(prompt);
            var first = previous.IndexOf(FixOneWords, StringComparison.Ordinal);
            var last = previous.IndexOf(FixTwoWords, StringComparison.Ordinal);

            (first >= 0 && first < last).ShouldBeTrue("both Fixes are handed, the older first");
            previous.ShouldContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
            previous.ShouldContain("<entry step=\"Fix, round 2\">", Case.Sensitive);
        }

        prompts[0].ShouldNotContain(SecondWords, Case.Sensitive);
        prompts[1].ShouldNotContain(JourneyWords, Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_FixAfterARoundWithTwoReviewers_IsHandedBothReviewersWordsLabelledByRole()
    {
        var run = JourneyRun();

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, EarlierReviewWords)
            .Sealed(4, FixWords)
            .Sealed(5, JourneyWords)
            .Sealed(6, SecondWords);

        var prompt = await scenario.PromptAsync(7);

        var journey = prompt.IndexOf("<review reviewer=\"the reviewer\">", StringComparison.Ordinal);
        var second = prompt.IndexOf("<review reviewer=\"the second reviewer\">", StringComparison.Ordinal);

        (journey >= 0 && journey < second).ShouldBeTrue("both reviews are handed, the reviewer's first");
        prompt.IndexOf(JourneyWords, StringComparison.Ordinal).ShouldBeGreaterThan(journey);
        prompt.IndexOf(SecondWords, StringComparison.Ordinal).ShouldBeGreaterThan(second);

        // Each is handed once, under its role, and not again in the thread.
        CountOf(JourneyWords, prompt).ShouldBe(1);
        CountOf(SecondWords, prompt).ShouldBe(1);
        prompt.ShouldContain("two fresh reviewers have read the change", Case.Sensitive);
    }
}
