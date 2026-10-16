using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>What one step can say about itself: which round of which loop it belongs to.</summary>
public sealed class RunStepTests
{
    [Fact]
    public void RoundIn_StepIsTheLoopsOwn_ReturnsItsRound()
    {
        var step = new RunStep
        {
            Name = "Fix",
            Kind = RunStepKind.Edit,
            Performer = RunPerformer.Agent,
            Origin = RunStepOrigin.ReviewLoop,
            Round = 3,
        };

        Assert.Equal(3, step.RoundIn(RunStepOrigin.ReviewLoop));
    }

    [Fact]
    public void RoundIn_StepIsAnotherLoops_ReturnsZero()
    {
        // A loop reads only its own rounds, so a step the check loop inserted is round 0 to the
        // review loop.
        var step = new RunStep
        {
            Name = "Fix",
            Kind = RunStepKind.Edit,
            Performer = RunPerformer.Agent,
            Origin = RunStepOrigin.CheckLoop,
            Round = 3,
        };

        Assert.Equal(0, step.RoundIn(RunStepOrigin.ReviewLoop));
        Assert.Equal(3, step.RoundIn(RunStepOrigin.CheckLoop));
    }

    [Fact]
    public void RoundIn_WorkflowStepWithNoRound_ReturnsZero()
    {
        // The default: a step copied from the workflow carries no origin of a loop and no round.
        var step = new RunStep
        {
            Name = "Edit",
            Kind = RunStepKind.Edit,
            Performer = RunPerformer.Agent,
        };

        Assert.Equal(RunStepOrigin.Workflow, step.Origin);
        Assert.Null(step.Round);
        Assert.All(Enum.GetValues<RunStepOrigin>(), origin => Assert.Equal(0, step.RoundIn(origin)));
    }

    [Fact]
    public void RoundIn_StepOfThatLoopWithNoRound_ReturnsZero()
    {
        var step = new RunStep
        {
            Name = "Fix",
            Kind = RunStepKind.Edit,
            Performer = RunPerformer.Agent,
            Origin = RunStepOrigin.ReviewLoop,
        };

        Assert.Equal(0, step.RoundIn(RunStepOrigin.ReviewLoop));
    }
}
