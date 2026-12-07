using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

/// <summary>What one step can say about itself: which round of which loop it belongs to.</summary>
public sealed class RunStepTests
{
    [Fact]
    public void RoundIn_StepIsTheLoopsOwn_ReturnsItsRound()
    {
        var step = StepBuilder.Of(RunStepKind.Edit).Named("Fix").InsertedBy(RunStepOrigin.ReviewLoop, 3).Build();

        step.RoundIn(RunStepOrigin.ReviewLoop).ShouldBe(3);
    }

    [Fact]
    public void RoundIn_StepIsAnotherLoops_ReturnsZero()
    {
        // A loop reads only its own rounds, so a step the Land loop inserted is round 0 to the
        // review loop.
        var step = StepBuilder.Of(RunStepKind.Edit).Named("Fix").InsertedBy(RunStepOrigin.LandLoop, 3).Build();

        step.RoundIn(RunStepOrigin.ReviewLoop).ShouldBe(0);
        step.RoundIn(RunStepOrigin.LandLoop).ShouldBe(3);
    }

    [Fact]
    public void RoundIn_WorkflowStepWithNoRound_ReturnsZero()
    {
        // The default: a step copied from the workflow carries no origin of a loop and no round.
        // Written out by hand, not with the step builder, so this reads the record's own defaults
        // rather than the builder's.
        var step = new RunStep { Name = "Edit", Kind = RunStepKind.Edit, Performer = RunPerformer.Agent };

        step.Origin.ShouldBe(RunStepOrigin.Workflow);
        step.Round.ShouldBeNull();
        Enum.GetValues<RunStepOrigin>().ShouldAllBe(origin => step.RoundIn(origin) == 0);
    }

    [Fact]
    public void RoundIn_StepOfThatLoopWithNoRound_ReturnsZero()
    {
        var step = StepBuilder.Of(RunStepKind.Edit).Named("Fix").InsertedBy(RunStepOrigin.ReviewLoop).Build();

        step.RoundIn(RunStepOrigin.ReviewLoop).ShouldBe(0);
    }
}
