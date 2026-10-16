using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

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
                Assert.True(match.Matches(Step(RunStepKind.Check, stage, origin)));
            }
        }
    }

    [Fact]
    public void Matches_StepOfAnotherKind_DoesNotMatch()
    {
        // Kind is never optional, or a loop would own steps it cannot judge.
        var match = new StepMatch { Kind = RunStepKind.Check };

        Assert.False(match.Matches(Step(RunStepKind.Edit, RunStage.Review, RunStepOrigin.Workflow)));
    }

    [Fact]
    public void Matches_OneStage_MatchesOnlyThatStage()
    {
        // A loop lives only inside its stage (ADR-008), so a Review in PlanReview must not start
        // the review loop.
        var match = new StepMatch { Kind = RunStepKind.Review, Stage = RunStage.Review };

        Assert.True(match.Matches(Step(RunStepKind.Review, RunStage.Review, RunStepOrigin.Workflow)));
        Assert.False(match.Matches(Step(RunStepKind.Review, RunStage.PlanReview, RunStepOrigin.Workflow)));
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

        Assert.True(match.Matches(Step(RunStepKind.Edit, RunStage.Review, RunStepOrigin.Workflow)));
        Assert.True(match.Matches(Step(RunStepKind.Edit, RunStage.Review, RunStepOrigin.ReviewLoop)));
        Assert.False(match.Matches(Step(RunStepKind.Edit, RunStage.Review, RunStepOrigin.CheckLoop)));
        Assert.False(match.Matches(Step(RunStepKind.Edit, RunStage.Review, RunStepOrigin.LandLoop)));
    }

    private static RunStep Step(RunStepKind kind, RunStage stage, RunStepOrigin origin) => new()
    {
        Name = "Any",
        Kind = kind,
        Performer = RunPerformer.Agent,
        Stage = stage,
        Origin = origin,
    };
}
