using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.RunModel;

/// <summary>
/// One kind of step a loop owns, matched by kind, stage and origin and nothing else.
/// </summary>
public sealed class StepMatchTests
{
    [Fact]
    public void Matches_NullStageAndNoOrigins_MatchesAnyStageAndOrigin()
    {
        // The check loop owns every Check wherever it sits, so an empty filter must match them all.
        var match = new StepMatch { Kind = RunStepKind.Check };

        foreach (var stage in Enum.GetValues<RunStage>())
        {
            foreach (var origin in Enum.GetValues<RunStepOrigin>())
            {
                match.Matches(Step(RunStepKind.Check, stage, origin)).ShouldBeTrue();
            }
        }
    }

    [Fact]
    public void Matches_StepOfAnotherKind_DoesNotMatch()
    {
        // Kind is never optional, or a loop would own steps it cannot judge.
        var match = new StepMatch { Kind = RunStepKind.Check };

        match.Matches(Step(RunStepKind.Edit, RunStage.Review, RunStepOrigin.Workflow)).ShouldBeFalse();
    }

    [Fact]
    public void Matches_OneStage_MatchesOnlyThatStage()
    {
        // A loop lives only inside its stage (ADR-008), so a Review in PlanReview must not start
        // the review loop.
        var match = new StepMatch { Kind = RunStepKind.Review, Stage = RunStage.Review };

        match.Matches(Step(RunStepKind.Review, RunStage.Review, RunStepOrigin.Workflow)).ShouldBeTrue();
        match.Matches(Step(RunStepKind.Review, RunStage.PlanReview, RunStepOrigin.Workflow)).ShouldBeFalse();
    }

    [Fact]
    public void Matches_SomeOrigins_MatchesOnlyThoseOrigins()
    {
        // The review loop must not take the check loop's Fix as its own, though it may sit in the
        // review stage, or one step would have two owners. The Land loop's Resolve is ruled out the same way.
        var match = new StepMatch
        {
            Kind = RunStepKind.Edit,
            Origins = [RunStepOrigin.Workflow, RunStepOrigin.ReviewLoop],
        };

        match.Matches(Step(RunStepKind.Edit, RunStage.Review, RunStepOrigin.Workflow)).ShouldBeTrue();
        match.Matches(Step(RunStepKind.Edit, RunStage.Review, RunStepOrigin.ReviewLoop)).ShouldBeTrue();
        match.Matches(Step(RunStepKind.Edit, RunStage.Review, RunStepOrigin.CheckLoop)).ShouldBeFalse();
        match.Matches(Step(RunStepKind.Edit, RunStage.Review, RunStepOrigin.LandLoop)).ShouldBeFalse();
    }

    [Fact]
    public void Matches_InBlockTrue_MatchesOnlyAStepWithAPart()
    {
        // An old run's workflow Check already sits in the Review stage, so only the part a step
        // carries tells the review block's Check from it.
        var match = new StepMatch { Kind = RunStepKind.Check, Stage = RunStage.Review, InBlock = true };

        match.Matches(Step(RunStepKind.Check, RunStage.Review, RunStepOrigin.Workflow, RunStepBlockPart.Tests)).ShouldBeTrue();
        match.Matches(Step(RunStepKind.Check, RunStage.Review, RunStepOrigin.Workflow)).ShouldBeFalse();
    }

    [Fact]
    public void Matches_InBlockFalse_MatchesOnlyAStepWithNoPart()
    {
        var match = new StepMatch { Kind = RunStepKind.Check, InBlock = false };

        match.Matches(Step(RunStepKind.Check, RunStage.Review, RunStepOrigin.Workflow)).ShouldBeTrue();
        match.Matches(Step(RunStepKind.Check, RunStage.Review, RunStepOrigin.Workflow, RunStepBlockPart.Tests)).ShouldBeFalse();
    }

    private static RunStep Step(RunStepKind kind, RunStage stage, RunStepOrigin origin, RunStepBlockPart? part = null)
    {
        var step = StepBuilder.Of(kind).Named("Any").InStage(stage).InsertedBy(origin);

        return (part is { } given ? step.InTheBlock(given) : step).Build();
    }
}
