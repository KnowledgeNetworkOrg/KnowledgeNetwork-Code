using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

/// <summary>
/// The review block: the Check and the Review as one piece, the tests first, then the reviews, then
/// the tests again if the reviews changed the code (ADR-013 §1).
/// </summary>
public sealed partial class LoopRulesTests
{
    private const RunStepBlockPart TestsPart = RunStepBlockPart.Tests;
    private const RunStepBlockPart ReviewsPart = RunStepBlockPart.Reviews;

    [Fact]
    public void OwnerOf_CheckInTheBlock_IsTheReviewLoop()
    {
        // The block's Check sits in the Review stage and carries its part, so the review loop owns it.
        LoopRules.OwnerOf(BlockCheck(W, null)).ShouldBeSameAs(LoopRules.Review);
    }

    [Fact]
    public void OwnerOf_CheckTheReviewLoopAddedInTheBlock_IsTheReviewLoop()
    {
        LoopRules.OwnerOf(BlockCheck(RL, 1)).ShouldBeSameAs(LoopRules.Review);
    }

    [Fact]
    public void AfterStepEnded_BlockCheckFails_AddsATestFixAndACheck()
    {
        // The tests come first: a Fix then the Check again, with no review between them. Positions:
        // Prepare 0, Plan 1, Edit 2, Check 3, Review 4, Land 5.
        var run = Around(BlockCheck(W, null), BlockReview(W, null, RunStepState.Waiting));

        var decision = Ended(run, 3, check: CheckVerdict.Fail);

        decision.Loop.ShouldBe(RL);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.EndsAsFixRequested.ShouldBeTrue();
        decision.SentenceAdded.ShouldBe("A fix and another check follow.");
        AssertChange(decision.Change, 3, 6, RunStepKind.Check, RunStage.Review, added: 2);
        AssertStep(decision.Change!.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, RL, 1);
        AssertStep(decision.Change.Added[1], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, 3, RL, 1);
        decision.Change.Added.ShouldAllBe(step => step.BlockPart == TestsPart);
    }

    [Fact]
    public void AfterStepEnded_BlockCheckFails_TheTestFixCopiesTheEditsEffort()
    {
        var run = WithEditEffort(Around(BlockCheck(W, null), BlockReview(W, null, RunStepState.Waiting)), "xhigh");

        var decision = Ended(run, 3, check: CheckVerdict.Fail);

        decision.Change!.Added[0].Effort.ShouldBe("xhigh");
    }

    [Fact]
    public void AfterStepEnded_ReviewRevises_TheFixCopiesTheEditsEffort()
    {
        var run = WithEditEffort(Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review)), "xhigh");

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise);

        decision.Change!.Added[0].Effort.ShouldBe("xhigh");
    }

    [Fact]
    public void AfterStepEnded_BlockCheckFails_TheTestFixCopiesTheEditsPoint()
    {
        var run = WithEditPoint(Around(BlockCheck(W, null), BlockReview(W, null, RunStepState.Waiting)), 200_000);

        var decision = Ended(run, 3, check: CheckVerdict.Fail);

        decision.Change!.Added[0].CompactAt.ShouldBe(200_000);
    }

    [Fact]
    public void AfterStepEnded_ReviewRevises_TheFixCopiesTheEditsPoint()
    {
        var run = WithEditPoint(Around(ReviewStep(W, null), CheckStep(W, null, stage: RunStage.Review)), 200_000);

        var decision = Ended(run, 3, verdict: ReviewVerdict.Revise);

        decision.Change!.Added[0].CompactAt.ShouldBe(200_000);
    }

    private static Run WithEditEffort(Run run, string effort) =>
        WithEdit(run, step => step with { Effort = effort });

    private static Run WithEditPoint(Run run, int point) =>
        WithEdit(run, step => step with { CompactAt = point });

    private static Run WithEdit(Run run, Func<RunStep, RunStep> change)
    {
        var steps = run.Steps.ToList();
        var edit = steps.FindIndex(step => step.Kind == RunStepKind.Edit);
        steps[edit] = change(steps[edit]);

        return run with { Steps = [.. steps] };
    }

    [Fact]
    public void AfterStepEnded_TestFixThatChangedNothingAndSaidWhy_LeavesTheNextCheckToRun()
    {
        // A test Fix may change nothing if it says why (ADR-013's addendum of 2026-10-20): it
        // succeeds, the loop adds nothing, and the Check queued after it runs.
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested),
            BlockFix(TestsPart, 1),
            BlockCheck(RL, 1, RunStepState.Waiting),
            BlockReview(W, null, RunStepState.Waiting));

        var decision = Ended(run, 4);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_BlockCheckPassesBeforeAnyReview_AddsNothing()
    {
        // The Review the workflow placed is still waiting, so the reviews begin by themselves.
        var run = Around(BlockCheck(W, null), BlockReview(W, null, RunStepState.Waiting));

        var decision = Ended(run, 3, check: CheckVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_BlockCheckFailsAtItsLimit_AsksThePersonInTheTestsPart()
    {
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1),
            BlockCheck(RL, 1, RunStepState.FixRequested), BlockFix(TestsPart, 2),
            BlockCheck(RL, 2, RunStepState.FixRequested), BlockFix(TestsPart, 3),
            BlockCheck(RL, 3), BlockReview(W, null, RunStepState.Waiting));

        var decision = Ended(run, 9, check: CheckVerdict.Fail);

        decision.Loop.ShouldBe(RL);
        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.EndsAsFixRequested.ShouldBeTrue();
        decision.SentenceAdded.ShouldBe("A person decides how to go on.");
        AssertChange(decision.Change, 9, 12, RunStepKind.Check, RunStage.Review, added: 1);
        AssertDecision(decision.Change!.Added[0], RL, 3, "Three rounds of fixes did not make the check pass.");
        decision.Change.Added[0].BlockPart.ShouldBe(TestsPart);
    }

    [Fact]
    public void AfterStepEnded_BlockCheckBelowItsLimit_GoesAgainWithTheNextRound()
    {
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1),
            BlockCheck(RL, 1, RunStepState.FixRequested), BlockFix(TestsPart, 2),
            BlockCheck(RL, 2), BlockReview(W, null, RunStepState.Waiting));

        var decision = Ended(run, 7, check: CheckVerdict.Fail);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.Change!.Added.Select(step => step.Round).ShouldBe([3, 3]);
    }

    [Fact]
    public void AfterStepEnded_BlockCheckCarryingALowerLimit_AsksAtThatLimit()
    {
        // The limit is the person's setting the run copied onto its Check, as the Land loop's is.
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested) with { MaxFixes = 1 },
            BlockFix(TestsPart, 1),
            BlockCheck(RL, 1) with { MaxFixes = 1 },
            BlockReview(W, null, RunStepState.Waiting));

        Ended(run, 5, check: CheckVerdict.Fail).Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void AfterStepEnded_BlockCheckWithNoLimit_AsksAfterTheDefaultNumberOfFixes()
    {
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested) with { MaxFixes = null }, BlockFix(TestsPart, 1),
            BlockCheck(RL, 1, RunStepState.FixRequested) with { MaxFixes = null }, BlockFix(TestsPart, 2),
            BlockCheck(RL, 2, RunStepState.FixRequested) with { MaxFixes = null }, BlockFix(TestsPart, 3),
            BlockCheck(RL, 3) with { MaxFixes = null },
            BlockReview(W, null, RunStepState.Waiting));

        Ended(run, 9, check: CheckVerdict.Fail).Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void AfterStepEnded_TestFixesSeparatedByReviewsFromEarlierOnes_CountsOnlyThoseInARow()
    {
        // Two test Fixes, a sign-off, then two more: the count walks back over the tests part and
        // stops at the Review, so the fourth Fix is never reached by it.
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1),
            BlockCheck(RL, 1, RunStepState.FixRequested), BlockFix(TestsPart, 2),
            BlockCheck(RL, 2), BlockReview(W, null),
            BlockFix(ReviewsPart, 3), BlockReview(RL, 3),
            BlockCheck(RL, 3, RunStepState.FixRequested), BlockFix(TestsPart, 4),
            BlockCheck(RL, 4, RunStepState.FixRequested), BlockFix(TestsPart, 5),
            BlockCheck(RL, 5));

        var decision = Ended(run, 3 + 13 - 1, check: CheckVerdict.Fail);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
    }

    [Fact]
    public void AfterStepEnded_BlockCheckBlocked_AsksThePersonWithNoFix()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null, RunStepState.Waiting));

        var decision = Ended(run, 3, check: CheckVerdict.Blocked);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.EndsAsFixRequested.ShouldBeTrue();
        decision.SentenceAdded.ShouldBe("A person decides how to go on.");
        AssertChange(decision.Change, 3, 6, RunStepKind.Check, RunStage.Review, added: 1);
        AssertDecision(
            decision.Change!.Added[0],
            RL,
            0,
            "The check was blocked by something outside the change, so no fix was tried.");
        decision.Change.Added[0].BlockPart.ShouldBe(TestsPart);
    }

    [Fact]
    public void AfterStepEnded_BlockCheckSaidNothing_Passes()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null, RunStepState.Waiting));

        var decision = Ended(run, 3, succeeded: false, check: null);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
        decision.EndsAsFixRequested.ShouldBeFalse();
    }

    [Fact]
    public void AfterStepEnded_ReviewReviseAfterTestFixes_AddsAFixAndAReviewWithTheNextRound()
    {
        // One sequence of rounds runs across the block, so the review round follows the test rounds.
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1),
            BlockCheck(RL, 1), BlockReview(W, null));

        var decision = Ended(run, 6, verdict: ReviewVerdict.Revise);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        AssertChange(decision.Change, 6, 8, RunStepKind.Review, RunStage.Review, added: 2);
        AssertStep(decision.Change!.Added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, RL, 2);
        AssertStep(decision.Change.Added[1], "Review", RunStepKind.Review, RunPerformer.Agent, ReviewAgent, ReviewModel, 5, RL, 2);
        decision.Change.Added.ShouldAllBe(step => step.BlockPart == ReviewsPart);
    }

    [Fact]
    public void AfterStepEnded_ReviewSignsOffWithNoFixSinceTheCheckPassed_AddsNoCheck()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null));

        var decision = Ended(run, 4, verdict: ReviewVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_ReviewSignsOffAfterTestFixesThatPassedTheCheck_AddsNoCheck()
    {
        // The Check passed after the test Fixes, and nothing changed the code since.
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1),
            BlockCheck(RL, 1), BlockReview(W, null));

        Ended(run, 6, verdict: ReviewVerdict.Pass).Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_ReviewSignsOffAfterAReviewFix_AddsTheCheckAloneInTheSignOffsRound()
    {
        var run = Around(
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1));

        var decision = Ended(run, 6, verdict: ReviewVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.EndsAsFixRequested.ShouldBeFalse();
        AssertChange(decision.Change, 6, 8, RunStepKind.Review, RunStage.Review, added: 1);
        AssertStep(decision.Change!.Added[0], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, 3, RL, 1);
        decision.Change.Added[0].BlockPart.ShouldBe(TestsPart);
    }

    [Fact]
    public void AfterStepEnded_ReviewSignsOffAfterAReviewFixButTheTestsEnded_AddsNoCheck()
    {
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested),
            BlockDecision(TestsPart, 0, DecideAnswer.ContinueWithoutResolution),
            BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1));

        Ended(run, 7, verdict: ReviewVerdict.Pass).Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_ReviewMinorAtBalanced_GoesRound()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null)) with { Level = ReviewLevels.BalancedName };

        Ended(run, 4, verdict: ReviewVerdict.Minor).Outcome.ShouldBe(LoopOutcome.Again);
    }

    [Fact]
    public void AfterStepEnded_ReviewMinorAtLenient_IsCleanAndAsksTheSecondReviewerToSignOff()
    {
        // Lenient fixes Must fix only, so a MINOR is clean; it signs off with two, so the second
        // reviewer reviews the same code before the reviews are done.
        var run = Around(BlockCheck(W, null), BlockReview(W, null)) with { Level = ReviewLevels.LenientName };

        var decision = Ended(run, 4, verdict: ReviewVerdict.Minor);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.Change!.Added.ShouldHaveSingleItem().ReviewerRole.ShouldBe(ReviewerRole.Second);
    }

    [Fact]
    public void AfterStepEnded_ReviewMinorAtMinimal_SignsOffWithOneReviewer()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null)) with { Level = ReviewLevels.MinimalName };

        var decision = Ended(run, 4, verdict: ReviewVerdict.Minor);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_BlockCheckPassesAfterATestFixFollowingASignOff_AddsAReviewAlone()
    {
        // The reviews read the test Fixes the sign-off never saw, with no Fix before them.
        var run = Around(
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockCheck(RL, 1, RunStepState.FixRequested), BlockFix(TestsPart, 2), BlockCheck(RL, 2));

        var decision = Ended(run, 9, check: CheckVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        AssertChange(decision.Change, 9, 11, RunStepKind.Check, RunStage.Review, added: 1);
        AssertStep(decision.Change!.Added[0], "Review", RunStepKind.Review, RunPerformer.Agent, ReviewAgent, ReviewModel, 5, RL, 3);
        decision.Change.Added[0].BlockPart.ShouldBe(ReviewsPart);
    }

    [Fact]
    public void AfterStepEnded_BlockCheckPassesAfterTheReviewsEnded_AddsNoReview()
    {
        var run = Around(
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockDecision(ReviewsPart, 1, DecideAnswer.ContinueWithoutResolution),
            BlockCheck(RL, 1, RunStepState.FixRequested), BlockFix(TestsPart, 2), BlockCheck(RL, 2));

        var decision = Ended(run, 10, check: CheckVerdict.Pass);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_ReviewAfterATestsRoundAndFixesInBetween_CountsReviewFixesAcrossTheBlock()
    {
        // Five review Fixes since the reviews' last decision, though test Fixes came between: the
        // count passes over them and does not restart.
        var last = BlockReview(RL, 7);
        var run = Around(
            BlockCheck(W, null), BlockReview(W, null),
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockFix(ReviewsPart, 2), BlockReview(RL, 2),
            BlockCheck(RL, 2, RunStepState.FixRequested), BlockFix(TestsPart, 3), BlockCheck(RL, 3),
            BlockReview(RL, 4),
            BlockFix(ReviewsPart, 5), BlockReview(RL, 5),
            BlockFix(ReviewsPart, 6), BlockReview(RL, 6),
            BlockFix(ReviewsPart, 7), last);

        Ended(run, Position(run, last), verdict: ReviewVerdict.Revise).Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void AfterStepEnded_ReviewWithOneFewerReviewFix_GoesAgain()
    {
        var last = BlockReview(RL, 6);
        var run = Around(
            BlockCheck(W, null), BlockReview(W, null),
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockFix(ReviewsPart, 2), BlockReview(RL, 2),
            BlockCheck(RL, 2, RunStepState.FixRequested), BlockFix(TestsPart, 3), BlockCheck(RL, 3),
            BlockReview(RL, 4),
            BlockFix(ReviewsPart, 5), BlockReview(RL, 5),
            BlockFix(ReviewsPart, 6), last);

        Ended(run, Position(run, last), verdict: ReviewVerdict.Revise).Outcome.ShouldBe(LoopOutcome.Again);
    }

    [Fact]
    public void AfterStepEnded_ReviewCarryingALowerLimit_AsksAtThatLimit()
    {
        var last = BlockReview(RL, 1) with { MaxFixes = 1 };
        var run = Around(BlockCheck(W, null), BlockReview(W, null) with { MaxFixes = 1 }, BlockFix(ReviewsPart, 1), last);

        var decision = Ended(run, Position(run, last), verdict: ReviewVerdict.Revise);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.Change!.Added[0].BlockPart.ShouldBe(ReviewsPart);
        decision.Change.Added[0].Detail.ShouldBe(
            "One round of review did not reach a clean review, and no required finding is still open.");
    }

    [Fact]
    public void AfterStepEnded_ReviewAtItsLimitWithARequiredFindingOpen_SaysOneIsStillOpen()
    {
        // The limit names what is left, counted from the ledger with the review's own presses applied.
        var last = BlockReview(RL, 1) with { MaxFixes = 1 };
        var run = Around(BlockCheck(W, null), BlockReview(W, null) with { MaxFixes = 1 }, BlockFix(ReviewsPart, 1), last);

        var decision = Ended(
            run,
            Position(run, last),
            verdict: ReviewVerdict.Revise,
            findings: Presses(Found("R1-1", FindingBucket.MustFix)));

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.Change!.Added[0].Detail.ShouldBe(
            "One round of review did not reach a clean review, and 1 required finding is still open.");
    }

    [Theory]
    [InlineData(ReviewLevels.MinimalName, FindingBucket.Optional, ReviewVerdict.Minor)]
    [InlineData(ReviewLevels.BalancedName, FindingBucket.Nit, ReviewVerdict.Pass)]
    public void AfterStepEnded_ReviewWithOnlyAnUnrequiredFinding_EndsWithoutAsking(
        string level,
        FindingBucket bucket,
        ReviewVerdict verdict)
    {
        // The clean review is decided before the limit is looked at: an Optional finding is not
        // required at Minimal, a Nit not at Balanced, so neither sends the run to the person.
        var last = BlockReview(RL, 1) with { MaxFixes = 1 };
        var run = AtLevel(
            level,
            BlockCheck(W, null),
            BlockReview(W, null) with { MaxFixes = 1 },
            BlockFix(ReviewsPart, 1),
            last);

        var decision = Ended(
            run,
            6,
            verdict: verdict,
            findings: Presses(Found("R1-1", bucket)));

        decision.Outcome.ShouldNotBe(LoopOutcome.AskThePerson);
        (decision.Change?.Added ?? []).ShouldNotContain(step => step.Kind == RunStepKind.Edit);
    }

    [Fact]
    public void AfterStepEnded_ExhaustiveReviewAtItsLimitWithOnlyNits_PassesAtTheCutoffAndStillAddsTheCheck()
    {
        // Under Exhaustive a Nit is required, but a round that left only Nits is as far as another
        // round can get, so it passes and the Nits are listed on the pull request instead. Passing
        // is still the sign-off, so a Fix that came after the Check brings the Check back.
        var last = BlockReview(RL, 1) with { MaxFixes = 1 };
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            BlockCheck(W, null),
            BlockReview(W, null) with { MaxFixes = 1 },
            BlockFix(ReviewsPart, 1),
            last);

        var decision = Ended(
            run,
            6,
            verdict: ReviewVerdict.Pass,
            findings: Presses(Found("R1-1", FindingBucket.Nit)));

        decision.Kind.ShouldBe(LoopDecisionKind.CheckAgain);
        decision.Outcome.ShouldBe(LoopOutcome.Again);
        decision.LeftNitsAtCutoff.ShouldBeTrue();
        decision.SentenceAdded.ShouldBeNull();

        var added = decision.Change!.Added.ShouldHaveSingleItem();

        (added.Kind, added.BlockPart).ShouldBe((RunStepKind.Check, TestsPart));
    }

    [Fact]
    public void AfterStepEnded_ExhaustiveBlockReviewAtItsLimitWithAMustFixOpen_AsksThePerson()
    {
        // The cutoff leaves only Nits: a Must fix still open is the person's to decide.
        var last = BlockReview(RL, 1) with { MaxFixes = 1 };
        var run = AtLevel(
            ReviewLevels.ExhaustiveName,
            BlockCheck(W, null),
            BlockReview(W, null) with { MaxFixes = 1 },
            BlockFix(ReviewsPart, 1),
            last);

        var decision = Ended(
            run,
            6,
            verdict: ReviewVerdict.Pass,
            findings: Presses(Found("R1-1", FindingBucket.MustFix)));

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        decision.LeftNitsAtCutoff.ShouldBeFalse();
        decision.Change!.Added.ShouldHaveSingleItem().Detail.ShouldBe(
            "One round of review did not reach a clean review, and 1 required finding is still open.");
    }

    [Fact]
    public void AfterStepEnded_ReviewAfterAJudgesPauseBetweenTwoRounds_DoesNotRestartTheCount()
    {
        // A judge's pause restarts no limit: only the review loop's own decision does.
        var last = BlockReview(RL, 2) with { MaxFixes = 2 };
        var run = Around(
            BlockCheck(W, null), BlockReview(W, null) with { MaxFixes = 2 },
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1) with { MaxFixes = 2 },
            BlockJudgeDecision(ReviewsPart, DecideAnswer.ContinueWithFeedback),
            BlockFix(ReviewsPart, 2), last);

        Ended(run, Position(run, last), verdict: ReviewVerdict.Revise).Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void AfterStepEnded_BlockCheckAfterAJudgesPauseBetweenTwoRounds_DoesNotRestartTheCount()
    {
        var last = BlockCheck(RL, 2) with { MaxFixes = 2 };
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested) with { MaxFixes = 2 }, BlockFix(TestsPart, 1),
            BlockCheck(RL, 1, RunStepState.FixRequested) with { MaxFixes = 2 },
            BlockJudgeDecision(TestsPart, DecideAnswer.ContinueWithFeedback),
            BlockFix(TestsPart, 2), last, BlockReview(W, null, RunStepState.Waiting));

        Ended(run, Position(run, last), check: CheckVerdict.Fail).Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Theory]
    [InlineData(DecideAnswer.ContinueWithFeedback)]
    [InlineData(DecideAnswer.ContinueWithoutResolution)]
    public void AfterStepEnded_BlockCheckAfterAHeldFilesPauseBetweenTwoRounds_DoesNotRestartTheCount(DecideAnswer answer)
    {
        // A pause carrying only held files is no part's decision: the tests' count runs on past it,
        // whichever Continue answered it.
        var last = BlockCheck(RL, 2) with { MaxFixes = 2 };
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested) with { MaxFixes = 2 }, BlockFix(TestsPart, 1),
            BlockCheck(RL, 1, RunStepState.FixRequested) with { MaxFixes = 2 },
            BlockHeldFilesPause(answer),
            BlockFix(TestsPart, 2), last, BlockReview(W, null, RunStepState.Waiting));

        Ended(run, Position(run, last), check: CheckVerdict.Fail).Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void PartEndedBy_AHeldFilesPauseContinuedWithoutResolution_EndsNoPart()
    {
        var pause = BlockHeldFilesPause(DecideAnswer.ContinueWithoutResolution);
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1), pause,
            BlockCheck(RL, 1, RunStepState.Waiting), BlockReview(W, null, RunStepState.Waiting));

        LoopRules.PartEndedBy(pause).ShouldBeNull();
        LoopRules.PartEnded(run, TestsPart).ShouldBeFalse();
        LoopRules.AfterAnswer(run, Position(run, pause), DecideAnswer.ContinueWithoutResolution)
            .Change!.EndedLoop.ShouldBeNull();
    }

    [Fact]
    public void AfterStepEnded_ReviewAfterATestsDecision_DoesNotRestartTheReviewCount()
    {
        // The tests part's own decision restarts the tests' count and nothing else.
        var last = BlockReview(RL, 3) with { MaxFixes = 2 };
        var run = Around(
            BlockCheck(W, null) with { MaxFixes = 2 }, BlockReview(W, null) with { MaxFixes = 2 },
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1) with { MaxFixes = 2 },
            BlockDecision(TestsPart, 1, DecideAnswer.ContinueWithFeedback),
            BlockFix(ReviewsPart, 2), last);

        Ended(run, Position(run, last), verdict: ReviewVerdict.Revise).Outcome.ShouldBe(LoopOutcome.AskThePerson);
    }

    [Fact]
    public void AfterStepEnded_ReviewAfterAReviewsDecision_CountsFromThatDecision()
    {
        // Continue with feedback at a reviews decision grants a fresh count.
        var last = BlockReview(RL, 3) with { MaxFixes = 2 };
        var run = Around(
            BlockCheck(W, null) with { MaxFixes = 2 }, BlockReview(W, null) with { MaxFixes = 2 },
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1) with { MaxFixes = 2 },
            BlockDecision(ReviewsPart, 1, DecideAnswer.ContinueWithFeedback),
            BlockFix(ReviewsPart, 2), last);

        Ended(run, Position(run, last), verdict: ReviewVerdict.Revise).Outcome.ShouldBe(LoopOutcome.Again);
    }

    [Fact]
    public void AfterStepEnded_ContinueWithFeedbackAtTheLimit_GrantsAnotherBatch()
    {
        // The limit is per pause: answering its decision with feedback gives the reviews another
        // batch of the same size rather than one more round at the limit.
        var atLimit = BlockReview(RL, 2) with { MaxFixes = 2 };
        var run = Around(
            BlockCheck(W, null) with { MaxFixes = 2 }, BlockReview(W, null) with { MaxFixes = 2 },
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1) with { MaxFixes = 2 },
            BlockFix(ReviewsPart, 2), atLimit);

        Ended(run, Position(run, atLimit), verdict: ReviewVerdict.Revise).Outcome.ShouldBe(LoopOutcome.AskThePerson);

        var last = BlockReview(RL, 3) with { MaxFixes = 2 };
        var continued = Around(
            BlockCheck(W, null) with { MaxFixes = 2 }, BlockReview(W, null) with { MaxFixes = 2 },
            BlockFix(ReviewsPart, 1), BlockReview(RL, 1) with { MaxFixes = 2 },
            BlockFix(ReviewsPart, 2), atLimit,
            BlockDecision(ReviewsPart, 2, DecideAnswer.ContinueWithFeedback),
            BlockFix(ReviewsPart, 3), last);

        Ended(continued, Position(continued, last), verdict: ReviewVerdict.Revise).Outcome.ShouldBe(LoopOutcome.Again);
    }

    [Fact]
    public void AfterStepEnded_ReviewRaisesAFlag_AsksThePersonInTheReviewsPart()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null));
        var flag = new Flag { Category = "scope", Question = "Is this inside the card?" };

        var decision = Ended(run, 4, flag: flag);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        AssertDecision(decision.Change!.Added[0], RL, 0, "scope: Is this inside the card?");
        decision.Change.Added[0].BlockPart.ShouldBe(ReviewsPart);
        decision.Change.Added[0].ReviewerQuestion.ShouldBeTrue();
    }

    [Fact]
    public void AfterStepEnded_ReviewFixRaisesAFlag_AsksThePersonAtTheFixsRound()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1, RunStepState.Waiting));
        var flag = new Flag { Category = "risky", Question = "May I delete the table?" };

        var decision = Ended(run, 5, flag: flag);

        decision.Outcome.ShouldBe(LoopOutcome.AskThePerson);
        AssertDecision(decision.Change!.Added[0], RL, 1, "risky: May I delete the table?");
        decision.Change.Added[0].BlockPart.ShouldBe(ReviewsPart);
    }

    [Fact]
    public void AfterStepEnded_TestFixEnds_AddsNothing()
    {
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1), BlockCheck(RL, 1, RunStepState.Waiting),
            BlockReview(W, null, RunStepState.Waiting));

        var decision = Ended(run, 4);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change.ShouldBeNull();
    }

    [Fact]
    public void AfterAnswer_TestsDecisionContinueWithoutResolutionBeforeTheWorkflowReview_AddsNothing()
    {
        // The reviews begin by themselves: the Review the workflow placed is still waiting.
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested), BlockDecision(TestsPart, 0), BlockReview(W, null, RunStepState.Waiting));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithoutResolution);

        decision.Outcome.ShouldBe(LoopOutcome.Passes);
        decision.Change!.Added.ShouldBeEmpty();
        decision.Change.Answer.ShouldBe(DecideAnswer.ContinueWithoutResolution);
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeTrue();
    }

    [Fact]
    public void AfterAnswer_ContinueWithoutResolutionBeforeASecondWorkflowReview_KeepsThatReview()
    {
        // A run stored before the block can hold a second Review the workflow wrote. The answer drops
        // only the loop's own queued steps, so that Review still runs.
        var run = Around(
            ReviewStep(W, null), Decision(RL, 0, RunStage.Review), ReviewStep(W, null) with { Name = "Second" });

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithoutResolution);

        decision.Change!.Added.ShouldBeEmpty();
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeTrue();
        run.Applying(decision.Change).Steps.Select(step => step.Name).ShouldBe(
            ["Prepare", "Plan", "Edit", "Review", "Decide", "Second", "Land"]);
    }

    [Fact]
    public void AfterAnswer_ContinueWithFeedbackBeforeASecondWorkflowReview_InsertsAFullRound()
    {
        // The workflow Review is not the loop's queued Review, so the fresh round goes directly after
        // the decision and the workflow's own Review still follows it.
        var run = Around(
            ReviewStep(W, null), Decision(RL, 0, RunStage.Review), ReviewStep(W, null) with { Name = "Second" });

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithFeedback);

        decision.Change!.Added.Select(step => (step.Kind, step.Name, step.Round)).ShouldBe(
            [(RunStepKind.Edit, "Fix", 1), (RunStepKind.Review, "Review", 1)]);
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeTrue();
        run.Applying(decision.Change).Steps.Select(step => step.Name).ShouldBe(
            ["Prepare", "Plan", "Edit", "Review", "Decide", "Fix", "Review", "Second", "Land"]);
    }

    [Fact]
    public void AfterAnswer_TestsDecisionContinueWithoutResolutionAfterAReturnToTheTests_AddsAReviewAlone()
    {
        var run = Around(
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockCheck(RL, 1, RunStepState.FixRequested), BlockFix(TestsPart, 2),
            BlockCheck(RL, 2, RunStepState.FixRequested), BlockDecision(TestsPart, 2));

        var decision = LoopRules.AfterAnswer(run, 10, DecideAnswer.ContinueWithoutResolution);

        var added = decision.Change!.Added.ShouldHaveSingleItem();

        AssertStep(added, "Review", RunStepKind.Review, RunPerformer.Agent, ReviewAgent, ReviewModel, 5, RL, 3);
        added.BlockPart.ShouldBe(ReviewsPart);
    }

    [Fact]
    public void AfterAnswer_TestsDecisionContinueWithoutResolutionAfterTheReviewsEnded_AddsNothing()
    {
        var run = Around(
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockDecision(ReviewsPart, 1, DecideAnswer.ContinueWithoutResolution),
            BlockCheck(RL, 1, RunStepState.FixRequested), BlockFix(TestsPart, 2),
            BlockCheck(RL, 2, RunStepState.FixRequested), BlockDecision(TestsPart, 2));

        LoopRules.AfterAnswer(run, 11, DecideAnswer.ContinueWithoutResolution).Change!.Added.ShouldBeEmpty();
    }

    [Fact]
    public void AfterAnswer_ReviewsDecisionContinueWithoutResolutionAfterAFix_AddsTheCheckAlone()
    {
        var run = Around(
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockDecision(ReviewsPart, 1));

        var decision = LoopRules.AfterAnswer(run, 7, DecideAnswer.ContinueWithoutResolution);

        var added = decision.Change!.Added.ShouldHaveSingleItem();

        AssertStep(added, "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, 3, RL, 1);
        added.BlockPart.ShouldBe(TestsPart);
    }

    [Fact]
    public void AfterAnswer_ReviewsDecisionContinueWithoutResolutionWithNoFixSinceTheCheckPassed_AddsNothing()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null), BlockDecision(ReviewsPart, 0));

        LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithoutResolution).Change!.Added.ShouldBeEmpty();
    }

    [Fact]
    public void AfterAnswer_ReviewsDecisionContinueWithoutResolutionAfterTheTestsEnded_AddsNothing()
    {
        // Both parts have ended without resolution, so the block ends.
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested),
            BlockDecision(TestsPart, 0, DecideAnswer.ContinueWithoutResolution),
            BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1), BlockDecision(ReviewsPart, 1));

        LoopRules.AfterAnswer(run, 8, DecideAnswer.ContinueWithoutResolution).Change!.Added.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(RL)]
    [InlineData(LL)]
    public void AfterAnswer_ContinueWithFeedbackAfterABlockedCheckWithAHeldFileOpen_IsCheckAgainAfterBlocked(
        RunStepOrigin loop)
    {
        // The first added step is the asked-again decision, so only the Kind says the answer ran the
        // Check again.
        var (run, at) = BlockedCheckAnsweredIn(loop);

        var decision = LoopRules.AfterAnswer(
            run,
            at,
            DecideAnswer.ContinueWithFeedback,
            openConcerns:
            [
                new PauseConcern
                {
                    Id = "9.1",
                    Kind = PauseConcernKind.LockedFiles,
                    Sentence = "`CLAUDE.md` differs from the version you last allowed.",
                    File = "CLAUDE.md",
                },
            ]);

        decision.Kind.ShouldBe(LoopDecisionKind.CheckAgainAfterBlocked);
        decision.Change!.Added[0].Origin.ShouldBe(RunStepOrigin.LockedFiles);
        decision.Change.Added.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(LoopDecisionKind.EndedWithoutAPassingCheck)]
    [InlineData(LoopDecisionKind.EndedWithOpenFindings)]
    [InlineData(LoopDecisionKind.FixAndCheckFromTheDecision)]
    [InlineData(LoopDecisionKind.FixAndReviewFromTheDecision)]
    public void AfterAnswer_EachDecisionTheReviewBlockMakes_NamesItsKind(LoopDecisionKind kind)
    {
        // The block sets these Kinds in its own branch, so the old loops' answers that share them do not cover it.
        BlockAnswerOfKind(kind).Kind.ShouldBe(kind);
    }

    private static LoopDecision BlockAnswerOfKind(LoopDecisionKind kind) => kind switch
    {
        LoopDecisionKind.EndedWithoutAPassingCheck => LoopRules.AfterAnswer(
            Around(
                BlockCheck(W, null, RunStepState.FixRequested),
                BlockDecision(TestsPart, 0), BlockReview(W, null, RunStepState.Waiting)),
            4,
            DecideAnswer.ContinueWithoutResolution),
        LoopDecisionKind.EndedWithOpenFindings => LoopRules.AfterAnswer(
            Around(
                BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
                BlockDecision(ReviewsPart, 1)),
            7,
            DecideAnswer.ContinueWithoutResolution),
        LoopDecisionKind.FixAndCheckFromTheDecision => LoopRules.AfterAnswer(
            Around(
                BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1),
                BlockCheck(RL, 1, RunStepState.FixRequested, CheckVerdict.Fail), BlockDecision(TestsPart, 1),
                BlockReview(W, null, RunStepState.Waiting)),
            6,
            DecideAnswer.ContinueWithFeedback),
        LoopDecisionKind.FixAndReviewFromTheDecision => LoopRules.AfterAnswer(
            Around(
                BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1), BlockCheck(RL, 1),
                BlockReview(W, null), BlockFix(ReviewsPart, 2), BlockReview(RL, 2), BlockDecision(ReviewsPart, 2)),
            9,
            DecideAnswer.ContinueWithFeedback),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static (Run Run, int At) BlockedCheckAnsweredIn(RunStepOrigin loop) => loop switch
    {
        RunStepOrigin.ReviewLoop => (Around(
            BlockCheck(W, null, RunStepState.FixRequested, CheckVerdict.Blocked),
            BlockDecision(TestsPart, 0), BlockReview(W, null, RunStepState.Waiting)), 4),
        RunStepOrigin.LandLoop => (Around(
            ReviewStep(W, null),
            CheckStep(W, null, CheckAgent, CheckModel, RunStage.Review),
            Resolve(1),
            CheckStep(LL, 1, CheckAgent, CheckModel, RunStage.Delivery) with { CheckVerdict = CheckVerdict.Blocked },
            Decision(LL, 1, RunStage.Delivery) with { ForACheck = true }), 7),
        _ => throw new ArgumentOutOfRangeException(nameof(loop), loop, null),
    };

    [Fact]
    public void AfterAnswer_BlockedTestsDecisionContinueWithFeedback_RunsTheCheckAloneInItsRound()
    {
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested, CheckVerdict.Blocked),
            BlockDecision(TestsPart, 0), BlockReview(W, null, RunStepState.Waiting));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithFeedback);

        decision.Outcome.ShouldBe(LoopOutcome.Again);
        var added = decision.Change!.Added.ShouldHaveSingleItem();

        AssertStep(added, "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, 3, RL, 0);
        added.BlockPart.ShouldBe(TestsPart);
    }

    [Fact]
    public void AfterAnswer_FailedTestsDecisionContinueWithFeedback_AddsATestFixAndACheckInTheNextRound()
    {
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1),
            BlockCheck(RL, 1, RunStepState.FixRequested, CheckVerdict.Fail), BlockDecision(TestsPart, 1),
            BlockReview(W, null, RunStepState.Waiting));

        var decision = LoopRules.AfterAnswer(run, 6, DecideAnswer.ContinueWithFeedback);

        decision.Change!.Added.Select(step => (step.Kind, step.Round, step.BlockPart)).ShouldBe(
            [(RunStepKind.Edit, 2, TestsPart), (RunStepKind.Check, 2, TestsPart)]);
        decision.Change.Added.Select(step => (step.Agent, step.Model)).ShouldBe(
            [(EditAgent, EditModel), (CheckAgent, CheckModel)]);
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeTrue();
        decision.Change.Answer.ShouldBe(DecideAnswer.ContinueWithFeedback);
    }

    [Fact]
    public void AfterAnswer_ReviewsDecisionContinueWithFeedback_AddsAFixAndAReviewInTheNextRound()
    {
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1), BlockCheck(RL, 1),
            BlockReview(W, null), BlockFix(ReviewsPart, 2), BlockReview(RL, 2), BlockDecision(ReviewsPart, 2));

        var decision = LoopRules.AfterAnswer(run, 9, DecideAnswer.ContinueWithFeedback);

        decision.Change!.Added.Select(step => (step.Kind, step.Round, step.BlockPart)).ShouldBe(
            [(RunStepKind.Edit, 3, ReviewsPart), (RunStepKind.Review, 3, ReviewsPart)]);
    }

    [Fact]
    public void AfterAnswer_FlaggedTestsFixDecisionContinueWithFeedback_AddsATestFixAndACheck()
    {
        // The Check the flagging Fix left waiting is dropped with the answer, and the fresh round
        // takes its place under a number of its own.
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1), BlockDecision(TestsPart, 1),
            BlockCheck(RL, 1, RunStepState.Waiting), BlockReview(W, null, RunStepState.Waiting));

        var decision = LoopRules.AfterAnswer(run, 5, DecideAnswer.ContinueWithFeedback);

        decision.Change!.Added.Select(step => (step.Kind, step.Round)).ShouldBe([(RunStepKind.Edit, 2), (RunStepKind.Check, 2)]);
    }

    [Fact]
    public void AfterAnswer_JudgesDecisionBeforeATestFixContinueWithoutResolution_EndsTheTestsPart()
    {
        var run = Around(
            BlockCheck(W, null, RunStepState.FixRequested), BlockJudgeDecision(TestsPart),
            BlockFix(TestsPart, 1, RunStepState.Waiting), BlockCheck(RL, 1, RunStepState.Waiting),
            BlockReview(W, null, RunStepState.Waiting));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithoutResolution);

        decision.Change!.EndedLoop.ShouldBe(RL);
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeTrue();
        decision.Change.Added.ShouldBeEmpty();
    }

    [Fact]
    public void AfterAnswer_JudgesDecisionBeforeAReviewTheLoopAdded_EndsTheReviewsPart()
    {
        var run = Around(
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockJudgeDecision(ReviewsPart),
            BlockFix(ReviewsPart, 2, RunStepState.Waiting), BlockReview(RL, 2, RunStepState.Waiting));

        var decision = LoopRules.AfterAnswer(run, 7, DecideAnswer.ContinueWithoutResolution);

        decision.Change!.EndedLoop.ShouldBe(RL);

        // A Fix came after the Check last passed, so the Check runs, in the round of the step before the pause.
        decision.Change.Added.ShouldHaveSingleItem().Kind.ShouldBe(RunStepKind.Check);
        decision.Change.Added[0].Round.ShouldBe(1);
    }

    [Fact]
    public void AfterAnswer_JudgesDecisionBeforeTheWorkflowsReview_EndsNothing()
    {
        // Before a step the workflow placed, Continue without resolution is feedback with no words.
        var run = Around(BlockCheck(W, null), BlockJudgeDecision(null), BlockReview(W, null, RunStepState.Waiting));

        var decision = LoopRules.AfterAnswer(run, 4, DecideAnswer.ContinueWithoutResolution);

        decision.Change!.EndedLoop.ShouldBeNull();
        decision.Change.DropsTheLoopsWaitingSteps.ShouldBeFalse();
        decision.Change.Added.ShouldBeEmpty();
    }

    [Fact]
    public void PartEndedBy_DecisionAnsweredContinueWithoutResolution_IsTheDecisionsPart()
    {
        LoopRules.PartEndedBy(BlockDecision(TestsPart, 1, DecideAnswer.ContinueWithoutResolution)).ShouldBe(TestsPart);
        LoopRules.PartEndedBy(BlockDecision(ReviewsPart, 1, DecideAnswer.ContinueWithoutResolution)).ShouldBe(ReviewsPart);
    }

    [Fact]
    public void PartEndedBy_DecisionAnsweredContinueWithFeedback_IsNone()
    {
        LoopRules.PartEndedBy(BlockDecision(TestsPart, 1, DecideAnswer.ContinueWithFeedback)).ShouldBeNull();
    }

    [Fact]
    public void PartEndedBy_DecisionWithNoPart_IsNone()
    {
        // A run stored before the block has no part on any step, so it ends none.
        LoopRules.PartEndedBy(BlockDecision(null, 1, DecideAnswer.ContinueWithoutResolution)).ShouldBeNull();
    }

    [Fact]
    public void PartEndedBy_JudgesDecisionThatEndedTheReviewLoop_IsItsPart()
    {
        var decision = BlockJudgeDecision(ReviewsPart, DecideAnswer.ContinueWithoutResolution) with { EndedLoop = RL };

        LoopRules.PartEndedBy(decision).ShouldBe(ReviewsPart);
    }

    [Fact]
    public void PartEndedBy_JudgesDecisionThatEndedNoLoop_IsNone()
    {
        LoopRules.PartEndedBy(BlockJudgeDecision(null, DecideAnswer.ContinueWithoutResolution)).ShouldBeNull();
    }

    [Fact]
    public void ReviewFollows_TestFixBeforeTheReviewsEnded_IsTrue()
    {
        var run = Around(BlockCheck(W, null, RunStepState.FixRequested), BlockFix(TestsPart, 1), BlockCheck(RL, 1), BlockReview(W, null));

        LoopRules.ReviewFollows(run, run.Steps[4]).ShouldBeTrue();
    }

    [Fact]
    public void ReviewFollows_TestFixAfterTheReviewsEnded_IsFalse()
    {
        var run = Around(
            BlockCheck(W, null), BlockReview(W, null), BlockFix(ReviewsPart, 1), BlockReview(RL, 1),
            BlockDecision(ReviewsPart, 1, DecideAnswer.ContinueWithoutResolution),
            BlockCheck(RL, 1, RunStepState.FixRequested), BlockFix(TestsPart, 2));

        LoopRules.ReviewFollows(run, run.Steps[^2]).ShouldBeFalse();
    }

    [Fact]
    public void ReviewFollows_LandLoopsFixInABlockRun_IsFalse()
    {
        // The Land loop's Fix after its own Check is not reviewed below Exhaustive (#422).
        var run = Around(BlockCheck(W, null), BlockReview(W, null), Fix(LL, 1) with { ForACheck = true });

        LoopRules.ReviewFollows(run, run.Steps[^2]).ShouldBeFalse();
    }

    [Fact]
    public void ReviewFollows_FixWithNoPart_IsFalse()
    {
        LoopRules.ReviewFollows(Run(Fix(LL, 1)), Fix(LL, 1)).ShouldBeFalse();
    }

    [Fact]
    public void AddSomeSteps_TestRound_AddsAFixThenTheCheckSharingARound()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null, RunStepState.Waiting));

        var added = LoopRules.AddSomeSteps(run, 3, BlockAddition.TestRound, 4);

        added.Select(step => (step.Kind, step.Origin, step.Round, step.BlockPart)).ShouldBe(
            [(RunStepKind.Edit, RL, 4, TestsPart), (RunStepKind.Check, RL, 4, TestsPart)]);
        AssertStep(added[0], "Fix", RunStepKind.Edit, RunPerformer.Agent, EditAgent, EditModel, null, RL, 4);
        AssertStep(added[1], "Check", RunStepKind.Check, RunPerformer.Agent, CheckAgent, CheckModel, 3, RL, 4);
    }

    [Fact]
    public void AddSomeSteps_ReviewRound_AddsAFixThenTheReviewSharingARound()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null));

        var added = LoopRules.AddSomeSteps(run, 4, BlockAddition.ReviewRound, 1);

        added.Select(step => (step.Kind, step.Origin, step.Round, step.BlockPart)).ShouldBe(
            [(RunStepKind.Edit, RL, 1, ReviewsPart), (RunStepKind.Review, RL, 1, ReviewsPart)]);
    }

    [Fact]
    public void AddSomeSteps_CheckAlone_AddsOnlyTheCheck()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null));

        var added = LoopRules.AddSomeSteps(run, 4, BlockAddition.CheckAlone, 0);

        added.ShouldHaveSingleItem().Kind.ShouldBe(RunStepKind.Check);
    }

    [Fact]
    public void AddSomeSteps_ReviewAlone_AddsOnlyTheReview()
    {
        var run = Around(BlockCheck(W, null), BlockReview(W, null));

        var added = LoopRules.AddSomeSteps(run, 4, BlockAddition.ReviewAlone, 2);

        added.ShouldHaveSingleItem().Kind.ShouldBe(RunStepKind.Review);
    }

    private static int Position(Run run, RunStep step) =>
        run.Steps.ToList().FindIndex(candidate => ReferenceEquals(candidate, step));

    private static RunStep BlockCheck(
        RunStepOrigin origin,
        int? round,
        RunStepState state = RunStepState.Succeeded,
        CheckVerdict? verdict = null) =>
        StepBuilder.Check()
            .InStage(RunStage.Review)
            .ByAgent(CheckAgent)
            .UsingModel(CheckModel)
            .AllowingFixes(3)
            .InsertedBy(origin, round)
            .InTheBlock(TestsPart)
            .Build() with { State = state, CheckVerdict = verdict };

    private static RunStep BlockReview(
        RunStepOrigin origin,
        int? round,
        RunStepState state = RunStepState.Succeeded) =>
        StepBuilder.Review()
            .InStage(RunStage.Review)
            .ByAgent(ReviewAgent)
            .UsingModel(ReviewModel)
            .AllowingFixes(5)
            .InsertedBy(origin, round)
            .InTheBlock(ReviewsPart)
            .Build() with { State = state };

    private static RunStep BlockFix(RunStepBlockPart part, int round, RunStepState state = RunStepState.Succeeded) =>
        Fix(RL, round) with { BlockPart = part, State = state };

    private static RunStep BlockDecision(RunStepBlockPart? part, int round, DecideAnswer? answer = null) =>
        Decision(RL, round, RunStage.Review, answer) with { BlockPart = part };

    private static RunStep BlockJudgeDecision(RunStepBlockPart? part, DecideAnswer? answer = null) =>
        Decision(RunStepOrigin.ConflictJudge, 0, RunStage.Review, answer) with { Round = null, BlockPart = part };

    /// <summary>A pause carrying only held files, as the walk writes one inside the block: no part of its own.</summary>
    private static RunStep BlockHeldFilesPause(DecideAnswer? answer = null) =>
        Decision(RunStepOrigin.LockedFiles, 0, RunStage.Review, answer) with
        {
            Round = null,
            BlockPart = null,
            Concerns =
            [
                new PauseConcern
                {
                    Id = "9.1",
                    Kind = PauseConcernKind.LockedFiles,
                    Sentence = "`CLAUDE.md` differs from the version you last allowed.",
                    File = "CLAUDE.md",
                    Answer = answer is null ? null : DecideAnswer.Allow,
                },
            ],
        };
}
