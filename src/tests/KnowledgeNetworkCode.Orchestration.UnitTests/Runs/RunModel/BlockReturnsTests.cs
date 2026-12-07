using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

public sealed class BlockReturnsTests
{
    [Fact]
    public void Count_ABlockThatWentBackTwice_ReadsTwo()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests))
            .Build();

        BlockReturns.Count(run).ShouldBe(2);
    }

    [Fact]
    public void Count_AFailingCheckItsFixAndTheCheckAgain_CountsOnce()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests))
            .Build();

        BlockReturns.Count(run).ShouldBe(1);
    }

    [Fact]
    public void Count_ABlockWithOnlyItsFirstCheckThenItsReviews_ReadsZero()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews))
            .Build();

        BlockReturns.Count(run).ShouldBe(0);
    }

    [Fact]
    public void Count_ACheckOrReviewOfTheLandLoop_IsNotABlockStep()
    {
        var afterALandCheck = RunBuilder.WithSteps(
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Check().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1))
            .Build();

        var afterALandReview = RunBuilder.WithSteps(
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests))
            .Build();

        BlockReturns.Count(afterALandCheck).ShouldBe(0);
        BlockReturns.Count(afterALandReview).ShouldBe(0);
    }
}
