using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

public sealed class StepAssignmentTests
{
    [Theory]
    [InlineData("Plan", StepRole.Plan, null)]
    [InlineData("Change", StepRole.Change, 1)]
    [InlineData("WorkflowFixAfterReview", StepRole.FixReview, 3)]
    [InlineData("AddedFixAfterFlaggingFix", StepRole.FixReview, 3)]
    [InlineData("FixAfterCheck", StepRole.FixCheck, 3)]
    [InlineData("LandFixAfterCheck", StepRole.FixCheck, 3)]
    [InlineData("ResolveAfterReview", StepRole.Resolve, 3)]
    [InlineData("Check", StepRole.Check, 1)]
    [InlineData("BlockReview", StepRole.Review, 2)]
    [InlineData("SecondReview", StepRole.SecondReview, 2)]
    public void Of_EachKindOfStep_GivesItsRole(
        string scenario,
        StepRole expected,
        int? answeredAt)
    {
        var (run, position) = RunFor(scenario);
        var assignment = StepAssignment.Of(run, position);

        assignment.Role.ShouldBe(expected);

        if (answeredAt is { } expectedAt)
        {
            assignment.Answered.HasValue.ShouldBeTrue();
            assignment.Answered.Value.Position.ShouldBe(expectedAt);
        }
        else
        {
            assignment.Answered.HasValue.ShouldBeFalse();
        }
    }

    [Fact]
    public void Of_ReviewInsideTheReviewStage_IsOwnedByTheReviewLoop()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review().InStage(RunStage.Review))
            .Build();

        StepAssignment.Of(run, 3).KeepsFindings.ShouldBeTrue();
    }

    [Fact]
    public void Of_ReviewOutsideTheReviewStage_IsNotOwnedByTheReviewLoop()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review().InStage(RunStage.PlanReview))
            .Build();

        StepAssignment.Of(run, 3).KeepsFindings.ShouldBeFalse();
    }

    [Fact]
    public void Of_ReviewAndFixOfTheLandLoop_KeepFindings()
    {
        // The Land loop's review must press findings and its Fix must answer them, as the block's do.
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Review()
                    .InStage(RunStage.Delivery)
                    .InsertedBy(RunStepOrigin.LandLoop, 1)
                    .AsReviewer(ReviewerRole.Second),
                StepBuilder.Edit()
                    .Named("Fix")
                    .InStage(RunStage.Delivery)
                    .InsertedBy(RunStepOrigin.LandLoop, 1))
            .Build();

        run = run.WithStep(5, step => step with { ForTheLandReview = true });

        StepAssignment.Of(run, 3).KeepsFindings.ShouldBeTrue();
        StepAssignment.Of(run, 4).KeepsFindings.ShouldBeTrue();

        var fix = StepAssignment.Of(run, 5);

        fix.Role.ShouldBe(StepRole.FixReview);
        fix.Answered!.Value.Position.ShouldBe(4);
        fix.KeepsFindings.ShouldBeTrue();
    }

    [Theory]
    [InlineData(RunStepKind.Prepare)]
    [InlineData(RunStepKind.Approve)]
    [InlineData(RunStepKind.Land)]
    public void Of_PrepareApproveOrLand_Throws(RunStepKind kind)
    {
        var run = RunBuilder.WithSteps(StepBuilder.Of(kind)).Build();

        Should.Throw<ArgumentOutOfRangeException>(() => StepAssignment.Of(run, 0));
    }

    [Theory]
    [InlineData(RunStepKind.Prepare)]
    [InlineData(RunStepKind.Approve)]
    [InlineData(RunStepKind.Land)]
    public void TryOf_PrepareApproveOrLand_GivesNull(RunStepKind kind)
    {
        var run = RunBuilder.WithSteps(StepBuilder.Of(kind)).Build();

        StepAssignment.TryOf(run, 0).ShouldBeNull();
    }

    private static (Run Run, int Position) RunFor(string scenario) => scenario switch
    {
        "Plan" => (Build(StepBuilder.Prepare(), StepBuilder.Plan()), 1),

        "Change" => (Build(StepBuilder.Prepare(), StepBuilder.Plan(), StepBuilder.Edit()), 2),

        "WorkflowFixAfterReview" => (Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Edit()), 4),

        "AddedFixAfterFlaggingFix" => (Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 2)), 5),

        "FixAfterCheck" => (Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Check(),
            StepBuilder.Edit()), 4),

        "LandFixAfterCheck" => (Build(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.LandLoop, 1))
            .WithStep(4, step => step with { ForACheck = true }), 4),

        "ResolveAfterReview" => (Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.LandLoop, 1)), 4),

        "Check" => (Build(StepBuilder.Prepare(), StepBuilder.Plan(), StepBuilder.Check()), 2),

        "BlockReview" => (Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Check().InTheBlock(RunStepBlockPart.Tests),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews).AsReviewer(ReviewerRole.Second),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews)), 5),

        "SecondReview" => (Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Check().InTheBlock(RunStepBlockPart.Tests),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews),
            StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews).AsReviewer(ReviewerRole.Second)), 5),

        _ => throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "No run for that scenario."),
    };

    private static Run Build(params StepBuilder[] steps) => RunBuilder.WithSteps(steps).Build();
}
