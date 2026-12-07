using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

/// <summary>
/// The review block with two reviewers: the sign-off, the earlier join by level, a round judged
/// once both have ended, and what clean means (ADR-013 §2, §4, §5).
/// </summary>
public sealed partial class LoopRulesTests
{
    private static readonly Flag ScopeFlag = new() { Category = "scope", Question = "Is this inside the card?" };

    private static readonly Flag AdrFlag = new() { Category = "adr", Question = "May I change the record?" };

    [Fact]
    public void AfterStepEnded_BalancedJourneyReviewClean_AddsTheSignOffRoundWithOnlyTheSecondReviewer()
    {
        var run = AtLevel(ReviewLevels.BalancedName, BlockCheck(W, null), BlockReview(W, null));

        var decision = Ended(run, 4, verdict: ReviewVerdict.Pass);

        decision.Loop.ShouldBe(RL);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        AssertChange(decision.Change, 4, 6, RunStepKind.Review, RunStage.Review, added: 1);

        var added = decision.Change!.Added[0];

        (added.Kind, added.ReviewerRole, added.Origin, added.BlockPart).ShouldBe(
            (RunStepKind.Review, ReviewerRole.Second, RL, ReviewsPart));
        added.State.ShouldBe(RunStepState.Waiting);
    }

    [Fact]
    public void AfterStepEnded_SignOffRound_TakesTheRoundOfTheCleanReview()
    {
        // The sign-off is the same round: the clean review counts for it, and is not run again.
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1));

        var decision = Ended(run, 6, verdict: ReviewVerdict.Pass);

        decision.Change!.InsertAfterPosition.ShouldBe(6);
        decision.Change.Added.ShouldHaveSingleItem().Round.ShouldBe(1);
    }

    [Theory]
    [InlineData(ReviewLevels.StrictName)]
    [InlineData(ReviewLevels.BalancedName)]
    [InlineData(ReviewLevels.LenientName)]
    [InlineData(ReviewLevels.ExhaustiveName)]
    public void AfterStepEnded_LevelThatSignsOffWithTwo_AddsTheSignOffAfterACleanReview(string level)
    {
        var run = AtLevel(level, BlockCheck(W, null), BlockReview(W, null));

        var added = Ended(run, 4, verdict: ReviewVerdict.Pass).Change!.Added.ShouldHaveSingleItem();

        added.ReviewerRole.ShouldBe(ReviewerRole.Second);
    }

    [Fact]
    public void AfterStepEnded_MinimalJourneyReviewClean_HasNoSecondReviewer()
    {
        var run = AtLevel(ReviewLevels.MinimalName, BlockCheck(W, null), BlockReview(W, null));

        var decision = Ended(run, 4, verdict: ReviewVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_MinimalWithManyReviews_NeverBringsInASecondReviewer()
    {
        var run = AtLevel(
            ReviewLevels.MinimalName,
            BlockCheck(W, null), BlockReview(W, null),
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockFix(ReviewsPart, 2), BlockReview(RL, 2),
            BlockFix(ReviewsPart, 3), BlockReview(RL, 3));

        var decision = Ended(run, 10, verdict: ReviewVerdict.Revise);

        decision.Change!.Added.Select(step => (step.Kind, step.ReviewerRole)).ShouldBe(
            [(RunStepKind.Edit, null), (RunStepKind.Review, ReviewerRole.Journey)]);
    }

    [Fact]
    public void AfterStepEnded_SecondReviewerCleanToo_EndsTheReviews()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null) with { ReviewVerdict = ReviewVerdict.Pass }, SecondReview(0));

        var decision = Ended(run, 5, verdict: ReviewVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_SecondReviewerObjects_AddsOneFixAndBothReviewersAgain()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null) with { ReviewVerdict = ReviewVerdict.Pass }, SecondReview(0));

        var decision = Ended(run, 5, verdict: ReviewVerdict.Revise);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        AssertChange(decision.Change, 5, 7, RunStepKind.Review, RunStage.Review, added: 3);
        decision.Change!.Added.Select(step => (step.Kind, step.ReviewerRole)).ShouldBe(
            [(RunStepKind.Edit, null), (RunStepKind.Review, ReviewerRole.Journey), (RunStepKind.Review, ReviewerRole.Second)]);
        decision.Change.Added.Select(step => step.Round).ShouldBe([1, 1, 1]);
        decision.Change.Added.ShouldAllBe(step => step.BlockPart == ReviewsPart);
    }

    [Fact]
    public void AfterStepEnded_JourneyReviewerObjectsInARoundWithBoth_IsJudgedOnlyAfterTheSecondHasEnded()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1),
            BlockReview(RL, 1), SecondReview(1, RunStepState.Waiting));

        var decision = Ended(run, 6, verdict: ReviewVerdict.Revise);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_BothCleanAfterAReviewFix_AddsTheCheckAloneInTheRound()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1),
            BlockReview(RL, 1) with { ReviewVerdict = ReviewVerdict.Pass }, SecondReview(1));

        var decision = Ended(run, 7, verdict: ReviewVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        var added = decision.Change!.Added.ShouldHaveSingleItem();

        (added.Kind, added.BlockPart, added.Round).ShouldBe((RunStepKind.Check, TestsPart, 1));
    }

    [Fact]
    public void AfterStepEnded_JourneyReviewerNotCleanButTheSecondIs_StillAddsAFixAndBoth()
    {
        // Both must be clean in the same round.
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1),
            BlockReview(RL, 1) with { ReviewVerdict = ReviewVerdict.Minor }, SecondReview(1));

        var decision = Ended(run, 7, verdict: ReviewVerdict.Pass);

        decision.Change!.Added.Select(step => step.Kind).ShouldBe(
            [RunStepKind.Edit, RunStepKind.Review, RunStepKind.Review]);
    }

    [Fact]
    public void AfterStepEnded_TestFixAfterTheSignOff_ReviewsBeginAgainWithBothReviewers()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1),
            BlockReview(RL, 1), SecondReview(1),
            BlockCheck(RL, 1, RunStepState.FixRequested), BlockFix(TestsPart, 2), BlockCheck(RL, 2));

        var decision = Ended(run, 10, check: CheckVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        AssertChange(decision.Change, 10, 12, RunStepKind.Check, RunStage.Review, added: 2);
        decision.Change!.Added.Select(step => (step.Kind, step.ReviewerRole, step.Round)).ShouldBe(
            [(RunStepKind.Review, ReviewerRole.Journey, 3), (RunStepKind.Review, ReviewerRole.Second, 3)]);
    }

    [Fact]
    public void AfterStepEnded_TestFixAfterAJourneyOnlyReview_ReviewsBeginAgainWithOneReviewer()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null) with { ReviewVerdict = ReviewVerdict.Revise },
            BlockCheck(RL, 1, RunStepState.FixRequested), BlockFix(TestsPart, 1), BlockCheck(RL, 1));

        var decision = Ended(run, 7, check: CheckVerdict.Pass);

        decision.Change!.Added.ShouldHaveSingleItem().ReviewerRole.ShouldBe(ReviewerRole.Journey);
    }

    [Fact]
    public void AfterStepEnded_StrictThirdReviewNotClean_AddsARoundWithBoth()
    {
        // Counted by reviews, the workflow's own first: the third brings the second reviewer in
        // for the round after it, though nothing is clean yet.
        var run = AtLevel(
            ReviewLevels.StrictName,
            BlockCheck(W, null), BlockReview(W, null),
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockFix(ReviewsPart, 2), BlockReview(RL, 2));

        var decision = Ended(run, 8, verdict: ReviewVerdict.Revise);

        decision.Change!.Added.Select(step => (step.Kind, step.ReviewerRole)).ShouldBe(
            [(RunStepKind.Edit, null), (RunStepKind.Review, ReviewerRole.Journey), (RunStepKind.Review, ReviewerRole.Second)]);
    }

    [Fact]
    public void AfterStepEnded_StrictSecondReviewNotClean_AddsARoundWithTheJourneyReviewerAlone()
    {
        var run = AtLevel(
            ReviewLevels.StrictName,
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1));

        var decision = Ended(run, 6, verdict: ReviewVerdict.Revise);

        decision.Change!.Added.Select(step => (step.Kind, step.ReviewerRole)).ShouldBe(
            [(RunStepKind.Edit, null), (RunStepKind.Review, ReviewerRole.Journey)]);
    }

    [Fact]
    public void AfterStepEnded_StrictTestRounds_AreNotCountedAsReviews()
    {
        // Two reviews ended, the second after two test rounds whose stored round numbers run on: the
        // stored rounds are not the count, so the journey reviewer is still alone.
        var run = AtLevel(
            ReviewLevels.StrictName,
            BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1), BlockCheck(RL, 1),
            BlockReview(W, null), BlockFix(ReviewsPart, 2), BlockReview(RL, 2));

        var decision = Ended(run, 8, verdict: ReviewVerdict.Revise);

        decision.Change!.Added.Select(step => step.ReviewerRole).ShouldBe([null, ReviewerRole.Journey]);
    }

    [Fact]
    public void AfterStepEnded_StrictThirdReviewClean_AddsTheSignOffFirst()
    {
        var run = AtLevel(
            ReviewLevels.StrictName,
            BlockCheck(W, null), BlockReview(W, null),
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockFix(ReviewsPart, 2), BlockReview(RL, 2));

        var decision = Ended(run, 8, verdict: ReviewVerdict.Pass);

        decision.Change!.Added.ShouldHaveSingleItem().ReviewerRole.ShouldBe(ReviewerRole.Second);
    }

    [Fact]
    public void AfterStepEnded_ExhaustiveSecondReviewNotClean_AddsARoundWithBoth()
    {
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1));

        var decision = Ended(run, 6, verdict: ReviewVerdict.Revise);

        decision.Change!.Added.Select(step => step.ReviewerRole).ShouldBe(
            [null, ReviewerRole.Journey, ReviewerRole.Second]);
    }

    [Fact]
    public void AfterStepEnded_ExhaustiveFirstReviewNotClean_AddsARoundWithTheJourneyReviewerAlone()
    {
        var run = AtLevel(ReviewLevels.ExhaustiveName, BlockCheck(W, null), BlockReview(W, null));

        var decision = Ended(run, 4, verdict: ReviewVerdict.Revise);

        decision.Change!.Added.Select(step => step.ReviewerRole).ShouldBe([null, ReviewerRole.Journey]);
    }

    [Fact]
    public void AfterStepEnded_BalancedNotCleanBeforeAnySecondReviewer_AddsARoundWithTheJourneyReviewerAlone()
    {
        // Balanced has the sign-off and no earlier join.
        var run = AtLevel(ReviewLevels.BalancedName, BlockCheck(W, null), BlockReview(W, null));

        var decision = Ended(run, 4, verdict: ReviewVerdict.Revise);

        decision.Change!.Added.Select(step => step.ReviewerRole).ShouldBe([null, ReviewerRole.Journey]);
    }

    [Fact]
    public void AfterStepEnded_ReviewRoundsAfterTheSecondReviewerJoined_EveryOneHasBoth()
    {
        // The sign-off failed, so it is a round with both; the one after it has both too, whether
        // or not the journey reviewer was clean.
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null), SecondReview(0),
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1), SecondReview(1));

        var decision = Ended(run, 8, verdict: ReviewVerdict.Revise);

        decision.Change!.Added.Select(step => step.ReviewerRole).ShouldBe(
            [null, ReviewerRole.Journey, ReviewerRole.Second]);
    }

    [Fact]
    public void AfterStepEnded_JourneyReviewNotCleanAfterASecondReviewerHasRun_AddsARoundWithBoth()
    {
        // From the first round that has a second-reviewer Review, every later round has both,
        // wherever the level would have brought the second reviewer in.
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null), SecondReview(0), BlockFix(ReviewsPart, 1), BlockReview(RL, 1));

        var decision = Ended(run, 7, verdict: ReviewVerdict.Revise);

        decision.Change!.Added.Select(step => step.ReviewerRole).ShouldBe(
            [null, ReviewerRole.Journey, ReviewerRole.Second]);
    }

    [Fact]
    public void AfterStepEnded_SecondReviewerReRaisesAJourneyFindingAndPressesPass_IsNotClean()
    {
        // The re-raise counts against the one who re-raised: R0-1 opens again, still the journey
        // reviewer's to answer, and the round is not both clean.
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null),
            BlockReview(W, null) with
            {
                ReviewVerdict = ReviewVerdict.Minor,
                Findings = Presses(Found("R0-1", FindingBucket.Optional)),
            },
            BlockFix(ReviewsPart, 1) with { Findings = Presses(answers: Said("R0-1", FindingAnswerKind.Fixed, "changed it")) },
            BlockReview(RL, 1) with
            {
                ReviewVerdict = ReviewVerdict.Pass,
                Findings = Presses(answers: Said("R0-1", FindingAnswerKind.Fixed)),
            },
            SecondReview(1));

        var decision = Ended(
            run, 7, verdict: ReviewVerdict.Pass, findings: Presses(Found("R0-1", FindingBucket.Optional)));

        decision.Change!.Added.Select(step => step.Kind).ShouldBe(
            [RunStepKind.Edit, RunStepKind.Review, RunStepKind.Review]);
    }

    [Fact]
    public void AfterStepEnded_SecondReviewerPressesPassAndRaisesNothingAgain_IsClean()
    {
        // The same run without the re-raise: both are clean, and a Fix came after the Check passed.
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null),
            BlockReview(W, null) with
            {
                ReviewVerdict = ReviewVerdict.Minor,
                Findings = Presses(Found("R0-1", FindingBucket.Optional)),
            },
            BlockFix(ReviewsPart, 1) with { Findings = Presses(answers: Said("R0-1", FindingAnswerKind.Fixed, "changed it")) },
            BlockReview(RL, 1) with
            {
                ReviewVerdict = ReviewVerdict.Pass,
                Findings = Presses(answers: Said("R0-1", FindingAnswerKind.Fixed)),
            },
            SecondReview(1));

        var decision = Ended(run, 7, verdict: ReviewVerdict.Pass);

        decision.Change!.Added.ShouldHaveSingleItem().Kind.ShouldBe(RunStepKind.Check);
    }

    [Fact]
    public void AfterStepEnded_ReviewerPressesPassWithItsOwnOptionalFindingOpenAtBalanced_IsNotClean()
    {
        var run = AtLevel(ReviewLevels.BalancedName, BlockCheck(W, null), BlockReview(W, null));

        var decision = Ended(
            run, 4, verdict: ReviewVerdict.Pass, findings: Presses(Found(null, FindingBucket.Optional)));

        decision.Change!.Added.Select(step => (step.Kind, step.ReviewerRole)).ShouldBe(
            [(RunStepKind.Edit, null), (RunStepKind.Review, ReviewerRole.Journey)]);
    }

    [Fact]
    public void AfterStepEnded_ReviewerPressesPassWithItsOwnOptionalFindingOpenAtLenient_IsClean()
    {
        // Lenient fixes Must fix only, so an open Optional finding is not its to wait for.
        var run = AtLevel(ReviewLevels.LenientName, BlockCheck(W, null), BlockReview(W, null));

        var decision = Ended(
            run, 4, verdict: ReviewVerdict.Pass, findings: Presses(Found(null, FindingBucket.Optional)));

        decision.Change!.Added.ShouldHaveSingleItem().ReviewerRole.ShouldBe(ReviewerRole.Second);
    }

    [Fact]
    public void AfterStepEnded_MinimalReviewerPressesPassWithItsOwnMustFixOpen_IsNotClean()
    {
        // At Minimal "clean" is no Must fix of its own open.
        var run = AtLevel(ReviewLevels.MinimalName, BlockCheck(W, null), BlockReview(W, null));

        var decision = Ended(
            run, 4, verdict: ReviewVerdict.Pass, findings: Presses(Found(null, FindingBucket.MustFix)));

        decision.Change!.Added.Select(step => step.Kind).ShouldBe([RunStepKind.Edit, RunStepKind.Review]);
    }

    [Fact]
    public void AfterStepEnded_ReviewerAnswersItsLastOpenFindingFixedAndPressesPass_IsClean()
    {
        // Its own presses are applied before the ledger is read, so the Fix's claim it has just
        // accepted no longer holds the review back.
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null),
            BlockReview(W, null) with
            {
                ReviewVerdict = ReviewVerdict.Minor,
                Findings = Presses(Found("R0-1", FindingBucket.Optional)),
            },
            BlockFix(ReviewsPart, 1) with { Findings = Presses(answers: Said("R0-1", FindingAnswerKind.Fixed, "changed it")) },
            BlockReview(RL, 1));

        var decision = Ended(
            run, 6, verdict: ReviewVerdict.Pass, findings: Presses(answers: Said("R0-1", FindingAnswerKind.Fixed)));

        decision.Change!.Added.ShouldHaveSingleItem().ReviewerRole.ShouldBe(ReviewerRole.Second);
    }

    [Fact]
    public void AfterStepEnded_ReviewerLeavesTheFixsClaimUnanswered_IsNotClean()
    {
        // The ledger reopens a finding of its own that a review leaves unanswered, whatever it pressed.
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null),
            BlockReview(W, null) with
            {
                ReviewVerdict = ReviewVerdict.Minor,
                Findings = Presses(Found("R0-1", FindingBucket.Optional)),
            },
            BlockFix(ReviewsPart, 1) with { Findings = Presses(answers: Said("R0-1", FindingAnswerKind.Fixed, "changed it")) },
            BlockReview(RL, 1));

        var decision = Ended(run, 6, verdict: ReviewVerdict.Pass, findings: Presses());

        decision.Change!.Added.Select(step => step.Kind).ShouldBe([RunStepKind.Edit, RunStepKind.Review]);
    }

    [Fact]
    public void AfterStepEnded_JourneyReviewerDropsAFindingTheSecondRaised_TheObjectionStandsWhileItIsKept()
    {
        // The journey reviewer's drop is ignored, and the second reviewer, who raised R0-1, keeps
        // it open while pressing PASS: its verdict does not outweigh its own open finding.
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null),
            BlockReview(W, null) with { ReviewVerdict = ReviewVerdict.Pass },
            SecondReview(0) with
            {
                ReviewVerdict = ReviewVerdict.Revise,
                Findings = Presses(Found("R0-1", FindingBucket.MustFix)),
            },
            BlockFix(ReviewsPart, 1) with
            {
                Findings = Presses(answers: Said("R0-1", FindingAnswerKind.NotFixed, "src/Reader.cs:2 is fine")),
            },
            BlockReview(RL, 1) with
            {
                ReviewVerdict = ReviewVerdict.Pass,
                Findings = Presses(answers: Said("R0-1", FindingAnswerKind.Dropped, "src/Reader.cs:2 is fine")),
            },
            SecondReview(1));

        var decision = Ended(
            run, 8, verdict: ReviewVerdict.Pass, findings: Presses(answers: Said("R0-1", FindingAnswerKind.StillOpen)));

        decision.Change!.Added.Select(step => step.Kind).ShouldBe(
            [RunStepKind.Edit, RunStepKind.Review, RunStepKind.Review]);
    }

    [Fact]
    public void AfterStepEnded_SecondReviewerAcceptsTheFixsReason_TheRoundIsClean()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null),
            BlockReview(W, null) with { ReviewVerdict = ReviewVerdict.Pass },
            SecondReview(0) with
            {
                ReviewVerdict = ReviewVerdict.Revise,
                Findings = Presses(Found("R0-1", FindingBucket.MustFix)),
            },
            BlockFix(ReviewsPart, 1) with
            {
                Findings = Presses(answers: Said("R0-1", FindingAnswerKind.NotFixed, "src/Reader.cs:2 is fine")),
            },
            BlockReview(RL, 1) with { ReviewVerdict = ReviewVerdict.Pass },
            SecondReview(1));

        var decision = Ended(
            run, 8, verdict: ReviewVerdict.Pass,
            findings: Presses(answers: Said("R0-1", FindingAnswerKind.Dropped, "src/Reader.cs:2 is fine")));

        decision.Change!.Added.ShouldHaveSingleItem().Kind.ShouldBe(RunStepKind.Check);
    }

    [Fact]
    public void AfterStepEnded_BothReviewersFlag_AsksOnceWithAQuestionForEach()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null) with { Flag = ScopeFlag }, SecondReview(0));

        var decision = Ended(run, 5, flag: AdrFlag);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.ReviewerQuestions.ShouldBe(
            [new ReviewerFlag(ReviewerRole.Journey, ScopeFlag), new ReviewerFlag(ReviewerRole.Second, AdrFlag)]);

        var asked = decision.Change!.Added.ShouldHaveSingleItem();

        (asked.Kind, asked.Detail, asked.ReviewerQuestion, asked.BlockPart).ShouldBe(
            (RunStepKind.Approve, LoopRules.ReviewersAskSentence, true, ReviewsPart));
    }

    [Fact]
    public void AfterStepEnded_OnlyTheSecondReviewerFlags_AsksOneQuestionNamingTheSecondReviewer()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName, BlockCheck(W, null), BlockReview(W, null), SecondReview(0));

        var decision = Ended(run, 5, flag: AdrFlag);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.ReviewerQuestions.ShouldBe([new ReviewerFlag(ReviewerRole.Second, AdrFlag)]);
        decision.Change!.Added.ShouldHaveSingleItem().Detail.ShouldBe(LoopRules.ReviewersAskSentence);
    }

    [Fact]
    public void AfterStepEnded_OnlyTheJourneyReviewerFlagged_AsksItsQuestionOnceTheSecondHasEnded()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null) with { Flag = ScopeFlag }, SecondReview(0));

        var decision = Ended(run, 5, verdict: ReviewVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.ReviewerQuestions.ShouldBe([new ReviewerFlag(ReviewerRole.Journey, ScopeFlag)]);
    }

    [Fact]
    public void AfterStepEnded_JourneyReviewerFlagsWhileItsPartnerComesAfter_DecidesNothingYet()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1),
            BlockReview(RL, 1), SecondReview(1, RunStepState.Waiting));

        var decision = Ended(run, 6, verdict: ReviewVerdict.Revise, flag: ScopeFlag);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
        decision.ReviewerQuestions.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_JourneyReviewWithNoPartnerFlags_MakesTodaysDecision()
    {
        var run = AtLevel(ReviewLevels.BalancedName, BlockCheck(W, null), BlockReview(W, null));

        var decision = Ended(run, 4, flag: ScopeFlag);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.ReviewerQuestions.ShouldBeNull();

        var asked = decision.Change!.Added.ShouldHaveSingleItem();

        asked.Detail.ShouldBe("scope: Is this inside the card?");
        asked.ReviewerQuestion.ShouldBeTrue();
    }

    [Fact]
    public void ConcernsOfQuestions_TwoReviewers_NumbersThemFromTheDecisionAndNamesEachReviewer()
    {
        var concerns = LoopRules.ConcernsOfQuestions(
            12, [new ReviewerFlag(ReviewerRole.Journey, ScopeFlag), new ReviewerFlag(ReviewerRole.Second, AdrFlag)]);

        concerns.Select(concern => concern.Id).ShouldBe(["12.1", "12.2"]);
        concerns.ShouldAllBe(concern => concern.Kind == PauseConcernKind.ReviewerQuestion);
        concerns.Select(concern => concern.Sentence).ShouldBe(
            ["Reviewer: scope: Is this inside the card?", "Second reviewer: adr: May I change the record?"]);
    }

    [Fact]
    public void AfterStepEnded_RoundWithBothReachesTheLimit_AsksThePersonOnce()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null) with { MaxFixes = 1 }, BlockFix(ReviewsPart, 1),
            BlockReview(RL, 1) with { MaxFixes = 1 }, SecondReview(1) with { MaxFixes = 1 });

        var decision = Ended(run, 7, verdict: ReviewVerdict.Revise);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.ReviewerQuestions.ShouldBeNull();

        var asked = decision.Change!.Added.ShouldHaveSingleItem();

        asked.Detail.ShouldBe(
            "One round of review did not reach a clean review, and no required finding is still open.");
        asked.BlockPart.ShouldBe(ReviewsPart);
    }

    [Fact]
    public void AfterStepEnded_ExhaustiveRoundWithBothAtTheLimitWithOnlyNits_PassesAtTheCutoffAndStillAddsTheCheck()
    {
        // Both readers left only Nits, so another round is as far as it can get: the round passes
        // and the Nits are listed on the pull request instead. Passing is the sign-off, so the
        // Check comes back after a review Fix.
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            BlockCheck(W, null), BlockReview(W, null) with { MaxFixes = 1 }, BlockFix(ReviewsPart, 1),
            BlockReview(RL, 1) with { MaxFixes = 1 }, SecondReview(1) with { MaxFixes = 1 });

        var decision = Ended(
            run, 7, verdict: ReviewVerdict.Pass, findings: Presses(Found("R1-2", FindingBucket.Nit)));

        decision.Kind.ShouldBe(LoopDecisionKind.CheckAgain);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.LeftNitsAtCutoff.ShouldBeTrue();

        var added = decision.Change!.Added.ShouldHaveSingleItem();

        (added.Kind, added.BlockPart).ShouldBe((RunStepKind.Check, TestsPart));
    }

    [Fact]
    public void AfterStepEnded_ExhaustiveRoundWithBothAtTheLimitWithAMustFix_AsksThePerson()
    {
        // Only a Nit is left for the cutoff: a Must fix still open is the person's to decide.
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            BlockCheck(W, null), BlockReview(W, null) with { MaxFixes = 1 }, BlockFix(ReviewsPart, 1),
            BlockReview(RL, 1) with { MaxFixes = 1 }, SecondReview(1) with { MaxFixes = 1 });

        var decision = Ended(
            run, 7, verdict: ReviewVerdict.Pass, findings: Presses(Found("R1-2", FindingBucket.MustFix)));

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.LeftNitsAtCutoff.ShouldBeFalse();
        decision.Change!.Added.ShouldHaveSingleItem().Detail.ShouldBe(
            "One round of review did not reach a clean review, and 1 required finding is still open.");
    }

    [Fact]
    public void AfterStepEnded_ExhaustiveRoundWithBothAtTheLimitJourneyHasAMustFix_AsksThePerson()
    {
        // The Must fix is the journey reviewer's, so the round is not clean before the cutoff is
        // read: the person decides, as they would if the second reviewer had raised it.
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            BlockCheck(W, null), BlockReview(W, null) with { MaxFixes = 1 }, BlockFix(ReviewsPart, 1),
            BlockReview(RL, 1) with
            {
                MaxFixes = 1,
                Findings = Presses(Found("R1-1", FindingBucket.MustFix)),
            },
            SecondReview(1) with { MaxFixes = 1 });

        var decision = Ended(run, 7, verdict: ReviewVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.LeftNitsAtCutoff.ShouldBeFalse();
        decision.Change!.Added.ShouldHaveSingleItem().Detail.ShouldBe(
            "One round of review did not reach a clean review, and 1 required finding is still open.");
    }

    [Fact]
    public void AfterStepEnded_SecondReviewerWhoDidNotSucceed_DecidesNothing()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null) with { ReviewVerdict = ReviewVerdict.Pass }, SecondReview(0));

        var decision = Ended(run, 5, succeeded: false);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_JourneyReviewerWhoDidNotSucceedWithItsPartnerAfter_DecidesNothing()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1),
            BlockReview(RL, 1), SecondReview(1, RunStepState.Waiting));

        var decision = Ended(run, 6, succeeded: false);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAfterARoundWithBoth_AddsARoundWithBoth()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null), SecondReview(0), BlockDecision(ReviewsPart, 0));

        var decision = LoopRules.AfterAnswer(run, 6, DecideAnswer.ContinueWithFeedback);

        decision.Change!.Added.Select(step => (step.Kind, step.ReviewerRole, step.Round)).ShouldBe(
            [(RunStepKind.Edit, null, 1), (RunStepKind.Review, ReviewerRole.Journey, 1), (RunStepKind.Review, ReviewerRole.Second, 1)]);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackBeforeAnySecondReviewer_AddsARoundWithOneReviewer()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName, BlockCheck(W, null), BlockReview(W, null), BlockDecision(ReviewsPart, 0));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithFeedback);

        decision.Change!.Added.Select(step => step.ReviewerRole).ShouldBe([null, ReviewerRole.Journey]);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAtABlockDecisionWithTwoReviewers_IsFixAndBothReviewersFromTheDecision()
    {
        // The round adds a Fix and a Review by each reviewer, so the log must say both review it.
        var run = AtLevel(
            ReviewLevels.StrictName,
            BlockCheck(W, null), BlockReview(W, null),
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockFix(ReviewsPart, 2), BlockReview(RL, 2), BlockDecision(ReviewsPart, 2));

        var decision = LoopRules.AfterAnswer(run, 9, DecideAnswer.ContinueWithFeedback);

        decision.Kind.ShouldBe(LoopDecisionKind.FixAndBothReviewersFromTheDecision);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackAfterTheReviewThatReachedStrictsCount_AddsARoundWithBoth()
    {
        // The third review paused before a second reviewer ever ran; the round the answer adds has
        // both, as it would had the review simply not been clean.
        var run = AtLevel(
            ReviewLevels.StrictName,
            BlockCheck(W, null), BlockReview(W, null),
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockFix(ReviewsPart, 2), BlockReview(RL, 2), BlockDecision(ReviewsPart, 2));

        var decision = LoopRules.AfterAnswer(run, 9, DecideAnswer.ContinueWithFeedback);

        decision.Change!.Added.Select(step => step.ReviewerRole).ShouldBe(
            [null, ReviewerRole.Journey, ReviewerRole.Second]);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackBeforeStrictsCount_AddsARoundWithTheJourneyReviewerAlone()
    {
        var run = AtLevel(
            ReviewLevels.StrictName,
            BlockCheck(W, null), BlockReview(W, null),
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1), BlockDecision(ReviewsPart, 1));

        var decision = LoopRules.AfterAnswer(run, 7, DecideAnswer.ContinueWithFeedback);

        decision.Change!.Added.Select(step => step.ReviewerRole).ShouldBe([null, ReviewerRole.Journey]);
    }

    [Fact]
    public void AfterAnswer_TestsDecisionContinueWithoutResolutionAfterASecondReviewer_AddsBothReviewers()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1), SecondReview(1),
            BlockCheck(RL, 1, RunStepState.FixRequested), BlockFix(TestsPart, 2),
            BlockCheck(RL, 2, RunStepState.FixRequested), BlockDecision(TestsPart, 2));

        var decision = LoopRules.AfterAnswer(run, 11, DecideAnswer.ContinueWithoutResolution);

        decision.Change!.Added.Select(step => step.ReviewerRole).ShouldBe(
            [ReviewerRole.Journey, ReviewerRole.Second]);
    }

    [Fact]
    public void AfterStepEnded_JourneyReviewAddedAfterARoundWithBoth_TakesTheJourneyPickNotTheSecondReviewers()
    {
        var run = AtLevel(
            ReviewLevels.BalancedName,
            BlockCheck(W, null), BlockReview(W, null), SecondReview(0)) with { Picks = OurPicks() };

        var decision = Ended(run, 5, verdict: ReviewVerdict.Revise);

        var journey = decision.Change!.Added[1];
        var second = decision.Change.Added[2];

        (journey.ReviewerRole, journey.Agent, journey.Model).ShouldBe(
            (ReviewerRole.Journey, ReviewAgent, ReviewModel));
        (second.ReviewerRole, second.Agent, second.Model, second.Effort).ShouldBe(
            (ReviewerRole.Second, "picked-second", "picked-model", "max"));
    }

    [Fact]
    public void AfterStepEnded_RunStoredBeforePicks_GivesTheSecondReviewerTheNearestReviewsAgent()
    {
        var run = AtLevel(ReviewLevels.BalancedName, BlockCheck(W, null), BlockReview(W, null));

        var added = Ended(run, 4, verdict: ReviewVerdict.Pass).Change!.Added.ShouldHaveSingleItem();

        (added.Agent, added.Model).ShouldBe((ReviewAgent, ReviewModel));
    }

    [Fact]
    public void AfterStepEnded_PlanReviewReviewAtBalanced_GetsNoSecondReviewer()
    {
        var run = Around(ReviewStep(W, null) with { Stage = RunStage.PlanReview }) with { Level = ReviewLevels.BalancedName };

        Ended(run, 3, verdict: ReviewVerdict.Pass).ShouldBeSameAs(LoopDecision.NothingToDo);
    }

    [Fact]
    public void AfterStepEnded_ReviewOfARunStoredBeforeTheBlockAtBalanced_GetsNoSecondReviewer()
    {
        // No step carries a part, so the run keeps the rules it started with.
        var run = Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review))
            with { Level = ReviewLevels.BalancedName };

        var decision = Ended(run, 3, verdict: ReviewVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void EndsARound_JourneyReviewWhosePartnerComesAfterIt_EndsNone()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null), SecondReview(0, RunStepState.Waiting));

        LoopRules.EndsARound(run, 4).ShouldBeFalse();
    }

    [Fact]
    public void EndsARound_SecondReviewerOfARound_EndsIt()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null), SecondReview(0));

        LoopRules.EndsARound(run, 5).ShouldBeTrue();
    }

    [Fact]
    public void EndsARound_JourneyReviewAlone_EndsIt()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null));

        LoopRules.EndsARound(run, 4).ShouldBeTrue();
    }

    [Fact]
    public void EndsARound_JourneyReviewOfARoundAfterAnEarlierRoundWithBoth_IsNotConfusedByTheEarlierPartner()
    {
        // The earlier round's second reviewer is before a Fix, so it is no partner of this review.
        var run = Around(
            BlockCheck(W, null), BlockReview(W, null), SecondReview(0), BlockFix(ReviewsPart, 1), BlockReview(RL, 1));

        LoopRules.EndsARound(run, 7).ShouldBeTrue();
    }

    [Fact]
    public void AddSomeSteps_SignOffRound_AddsTheSecondReviewerAloneInTheRound()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null));

        var added = LoopRules.AddSomeSteps(run, 4, BlockAddition.SignOffRound, 2);

        added.Select(step => (step.Kind, step.ReviewerRole, step.Origin, step.Round, step.BlockPart)).ShouldBe(
            [(RunStepKind.Review, ReviewerRole.Second, RL, 2, ReviewsPart)]);
    }

    [Fact]
    public void AddSomeSteps_ReviewRoundOfTwo_AddsAFixThenBothReviewersSharingARound()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null));

        var added = LoopRules.AddSomeSteps(run, 4, BlockAddition.ReviewRoundOfTwo, 1);

        added.Select(step => (step.Kind, step.ReviewerRole, step.Origin, step.Round, step.BlockPart)).ShouldBe(
        [
            (RunStepKind.Edit, null, RL, 1, ReviewsPart),
            (RunStepKind.Review, ReviewerRole.Journey, RL, 1, ReviewsPart),
            (RunStepKind.Review, ReviewerRole.Second, RL, 1, ReviewsPart),
        ]);
    }

    [Fact]
    public void AddSomeSteps_ReviewsOfTwo_AddsBothReviewersWithNoFix()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null));

        var added = LoopRules.AddSomeSteps(run, 4, BlockAddition.ReviewsOfTwo, 3);

        added.Select(step => (step.Kind, step.ReviewerRole, step.Round)).ShouldBe(
            [(RunStepKind.Review, ReviewerRole.Journey, 3), (RunStepKind.Review, ReviewerRole.Second, 3)]);
    }

    /// <summary>The run these steps make at a level, around a plan and an edit, every step numbered so the ledger can tell them apart.</summary>
    private static Run AtLevel(string level, params RunStep[] steps)
    {
        var run = Around(steps);

        return run with
        {
            Level = level,
            Steps = [.. run.Steps.Select((step, index) => step with { Id = index + 1 })],
            NextStepId = run.Steps.Count + 1,
        };
    }

    private static RunStep SecondReview(int round, RunStepState state = RunStepState.Succeeded) =>
        StepBuilder.Review()
            .InStage(RunStage.Review)
            .ByAgent("second-agent")
            .UsingModel("second-model")
            .AllowingFixes(5)
            .InsertedBy(RL, round)
            .InTheBlock(ReviewsPart)
            .AsReviewer(ReviewerRole.Second)
            .Build() with { State = state };

    private static FindingReport Found(string? id, FindingBucket bucket) => new()
    {
        Id = id,
        Bucket = bucket,
        What = "something is wrong",
        File = "src/Reader.cs",
        Line = 2,
        Breaks = "the card says so",
    };

    private static FindingAnswer[] Said(string id, FindingAnswerKind answer, string? because = null) =>
        [new FindingAnswer { Id = id, Answer = answer, Because = because }];

    private static StepFindings Presses(FindingReport? report = null, FindingAnswer[]? answers = null) => new()
    {
        Reports = report is null ? [] : [report],
        Answers = answers ?? [],
    };
}
