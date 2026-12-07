using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

public sealed class StepNamingTests
{
    [Fact]
    public void Of_EachLoopsStep_NamesItsLoop()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Edit())
            .Build();

        StepNaming.Of(run, run.Steps[0].Id)!.Loop.ShouldBe("review");
        StepNaming.Of(run, run.Steps[1].Id)!.Loop.ShouldBe("land");
        StepNaming.Of(run, run.Steps[2].Id)!.Loop.ShouldBeNull();
    }

    [Fact]
    public void Of_Reviews_NameTheirReviewerAndOtherStepsNone()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().AsReviewer(ReviewerRole.Journey),
                StepBuilder.Review().AsReviewer(ReviewerRole.Second),
                StepBuilder.Edit())
            .Build();

        StepNaming.Of(run, run.Steps[0].Id)!.Reviewer.ShouldBe(ReviewerRole.Journey);
        StepNaming.Of(run, run.Steps[1].Id)!.Reviewer.ShouldBe(ReviewerRole.Second);
        StepNaming.Of(run, run.Steps[2].Id)!.Reviewer.ShouldBeNull();
    }

    [Fact]
    public void Of_ADroppedStep_IsStillNamed()
    {
        var dropped = StepBuilder.Edit().Named("Fix").InsertedBy(RunStepOrigin.ReviewLoop, 2).Build() with { Id = 9 };
        var run = RunBuilder.WithSteps(StepBuilder.Edit()).Build() with { DroppedSteps = [dropped] };

        var named = StepNaming.Of(run, 9);

        named.ShouldNotBeNull();
        named.Name.ShouldBe("Fix");
        named.Round.ShouldBe(2);
        named.Loop.ShouldBe("review");
    }

    [Fact]
    public void Of_AStepWithNoStoredRound_IsNamedRoundZero()
    {
        // The record refuses a step below round 1, but a workflow step stores no round at all, and
        // the name a reader finds it by is round 0.
        var run = RunBuilder.WithSteps(StepBuilder.Edit()).Build();

        StepNaming.Of(run, run.Steps[0].Id)!.Round.ShouldBe(0);
    }
}
