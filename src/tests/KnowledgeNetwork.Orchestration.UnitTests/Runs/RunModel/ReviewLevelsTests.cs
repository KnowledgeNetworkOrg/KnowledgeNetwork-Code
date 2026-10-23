using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.RunModel;

/// <summary>The five review levels and every column of ADR-013 §3's table.</summary>
public sealed class ReviewLevelsTests
{
    [Fact]
    public void All_Always_HoldTheFiveColumnsOfTheTable()
    {
        ReviewLevels.All.Select(level => level.Name).ShouldBe(
            ["Exhaustive", "Strict", "Balanced", "Lenient", "Minimal"]);

        ReviewLevels.Exhaustive.Fixes.ShouldBe(
            [FindingBucket.MustFix, FindingBucket.Optional, FindingBucket.Nit]);
        ReviewLevels.Strict.Fixes.ShouldBe([FindingBucket.MustFix, FindingBucket.Optional]);
        ReviewLevels.Balanced.Fixes.ShouldBe([FindingBucket.MustFix, FindingBucket.Optional]);
        ReviewLevels.Lenient.Fixes.ShouldBe([FindingBucket.MustFix]);
        ReviewLevels.Minimal.Fixes.ShouldBe([FindingBucket.MustFix]);

        ReviewLevels.All.Select(level => level.SecondReviewerAfter).ShouldBe([2, 3, null, null, null]);
        ReviewLevels.All.Select(level => level.SignsOffWithTwo).ShouldBe([true, true, true, true, false]);
        ReviewLevels.All.Select(level => level.Patience).ShouldBe([3, 2, 1, 1, 1]);
        ReviewLevels.All.Select(level => level.ReviewsLandChange).ShouldBe([true, false, false, false, false]);
    }

    [Fact]
    public void All_Always_SayWhatTheSecondReviewerDoes()
    {
        ReviewLevels.All.Select(level => level.SecondReviewerPart).ShouldBe(
        [
            "joins after 2 reviews, and signs off",
            "joins after 3 reviews, and signs off",
            "signs off",
            "signs off",
            null,
        ]);
    }

    [Fact]
    public void All_Always_OfferEveryLevelButExhaustive()
    {
        ReviewLevels.All.Select(level => level.Offered).ShouldBe([false, true, true, true, true]);
    }

    [Fact]
    public void All_Always_DescribeEachLevelInOneNonEmptyLine()
    {
        ReviewLevels.All.ShouldAllBe(level => level.Description.Length > 0 && !level.Description.Contains('\n'));
    }

    [Fact]
    public void Strict_Always_NoLongerSaysItActsLikeBalanced()
    {
        // Its second reviewer is built, so it no longer waits on one.
        ReviewLevels.Strict.Description.ShouldBe("Fix Must fix and Optional findings; Nits may be left.");
    }
}
