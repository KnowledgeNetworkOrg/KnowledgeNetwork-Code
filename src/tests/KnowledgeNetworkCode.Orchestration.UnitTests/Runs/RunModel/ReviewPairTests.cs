using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

/// <summary>Which two Review steps of a run are one round's reviewers (ADR-013 §5).</summary>
public sealed class ReviewPairTests
{
    [Fact]
    public void At_JourneyAndSecondOfOneRound_FindsThePair()
    {
        ReviewPair.At(Pair(), 1).ShouldBe((1, 2));
        ReviewPair.At(Pair(), 2).ShouldBeNull();
    }

    [Fact]
    public void At_SecondReviewerAlone_FindsNone()
    {
        var run = RunBuilder.WithSteps(
            StepBuilder.Edit(),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
            StepBuilder.Land())
            .Build();

        ReviewPair.At(run, 1).ShouldBeNull();
    }

    [Fact]
    public void Containing_SecondOfThePair_FindsIt()
    {
        ReviewPair.Containing(Pair(), 2).ShouldBe((1, 2));
    }

    [Fact]
    public void SecondMayStartWhileBeforeRuns_PartnerRunning_Allows()
    {
        ReviewPair.SecondMayStartWhileBeforeRuns(Pair().Starting(1), 2).ShouldBeTrue();
    }

    [Fact]
    public void SecondMayStartWhileBeforeRuns_PartnerNotRunning_Refuses()
    {
        ReviewPair.SecondMayStartWhileBeforeRuns(Pair(), 2).ShouldBeFalse();
    }

    [Fact]
    public void NotSucceeded_OneOfThePairSucceeded_ListsOnlyTheOther()
    {
        ReviewPair.NotSucceeded(Pair().Failed(1, "The reviewer failed.").Succeeded(2, "Reviewed."), (1, 2))
            .ShouldBe([1]);

        ReviewPair.NotSucceeded(Pair().Succeeded(1, "Reviewed.").Interrupted(2, "The tool stopped."), (1, 2))
            .ShouldBe([2]);
    }

    [Fact]
    public void NotSucceeded_AReviewerStillWaiting_ListsOnlyTheOneThatEnded()
    {
        // A stop between the step before the round and its start interrupts the first reviewer and
        // leaves the second waiting; the second has no Retry to make, and the pair starts it.
        ReviewPair.NotSucceeded(Pair().Interrupted(1, "The tool stopped."), (1, 2)).ShouldBe([1]);
    }

    [Fact]
    public void SecondMayStartWhileBeforeRuns_AnotherReviewRunning_Refuses()
    {
        // The exception belongs to one round's pair, not to any second Review with a Review before it.
        var run = RunBuilder.WithSteps(
            StepBuilder.Edit(),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews).InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Check(),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 2).AsReviewer(ReviewerRole.Second),
            StepBuilder.Land())
            .Build()
            .Starting(1);

        ReviewPair.SecondMayStartWhileBeforeRuns(run, 3).ShouldBeFalse();
    }

    [Fact]
    public void At_LandLoopReviewersOfOneRound_FindsThePair()
    {
        var run = RunBuilder.WithSteps(
            StepBuilder.Edit(),
            StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Review().InStage(RunStage.Delivery)
                .InsertedBy(RunStepOrigin.LandLoop, 1).AsReviewer(ReviewerRole.Second),
            StepBuilder.Land())
            .Build();

        ReviewPair.At(run, 1).ShouldBe((1, 2));
        ReviewPair.Containing(run, 2).ShouldBe((1, 2));
    }

    [Fact]
    public void At_ABlockReviewFollowedByALandLoopOne_FindsNone()
    {
        // The two pairs never mix, even when they sit side by side.
        var run = RunBuilder.WithSteps(
            StepBuilder.Edit(),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews).InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InStage(RunStage.Delivery)
                .InsertedBy(RunStepOrigin.LandLoop, 1).AsReviewer(ReviewerRole.Second),
            StepBuilder.Land())
            .Build();

        ReviewPair.At(run, 1).ShouldBeNull();
        ReviewPair.At(run, 2).ShouldBeNull();
    }

    private static Run Pair() =>
        RunBuilder.WithSteps(
            StepBuilder.Edit(),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews).InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
            StepBuilder.Land())
            .Build();
}
