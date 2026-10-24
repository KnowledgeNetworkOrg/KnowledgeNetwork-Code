using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.TestSupport.Builders;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.Coordination;

/// <summary>What a list of steps must hold before a run can start at all.</summary>
public sealed class RunStartChecksTests
{
    [Theory]
    [MemberData(nameof(ListsWithACheck))]
    public void Unrunnable_AnyListWithACheck_LeavesNoCheckOutsideTheBlock(IReadOnlyList<WorkflowStep> list)
    {
        // StartAsync puts every list through WithReviewBlock before Unrunnable reads it. Either the
        // list is refused, or every Check it still holds is the block's.
        var blocked = Workflow.WithReviewBlock(list);

        if (RunStartChecks.Unrunnable(blocked) is not null)
        {
            return;
        }

        Workflow.NewSteps(blocked)
            .Where(step => step.Kind == RunStepKind.Check)
            .ShouldAllBe(step => step.BlockPart != null);
    }

    [Fact]
    public void Unrunnable_TheDefaultList_RunsWithItsCheckInTheBlock()
    {
        // Without this, a change that refused every list would pass the theory above.
        var blocked = Workflow.WithReviewBlock(Workflow.Default.Steps);

        RunStartChecks.Unrunnable(blocked).ShouldBeNull();
        Workflow.NewSteps(blocked).ShouldContain(step => step.Kind == RunStepKind.Check && step.BlockPart != null);
    }

    public static IEnumerable<object[]> ListsWithACheck() =>
    [
        [Workflow.Default.Steps],
        [WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit,
            RunStepKind.Check, RunStepKind.Check, RunStepKind.Review, RunStepKind.Land)],
        [WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Check,
            RunStepKind.Edit, RunStepKind.Review, RunStepKind.Land)],
        [WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit,
            RunStepKind.Review, RunStepKind.Land, RunStepKind.Check)],
        [WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit,
            RunStepKind.Check, RunStepKind.Land)],
        [WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Check,
            RunStepKind.Review, RunStepKind.Land)],
    ];
}
