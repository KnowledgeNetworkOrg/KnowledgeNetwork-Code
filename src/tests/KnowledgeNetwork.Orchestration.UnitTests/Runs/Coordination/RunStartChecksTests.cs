using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.TestSupport.Builders;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.Coordination;

/// <summary>What a list of steps must hold before a run can start at all.</summary>
public sealed class RunStartChecksTests
{
    public static TheoryData<IReadOnlyList<WorkflowStep>, string> Refusals => new()
    {
        {
            Array.Empty<WorkflowStep>(),
            "This list of steps is empty. A run needs at least a prepare step first and a land step last."
        },
        {
            WorkflowStepsBuilder.OfKinds(RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Land),
            "A run's first step must be a prepare step, because every other step works inside the copy it makes."
        },
        {
            Workflow.WithReviewBlock(
                WorkflowStepsBuilder.OfKinds(RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check)),
            "A run's last step must be a land step, because nothing else publishes the work."
        },
        {
            Workflow.WithReviewBlock(
                WorkflowStepsBuilder.OfKinds(RunStepKind.Prepare, RunStepKind.Review, RunStepKind.Land)),
            "This list's first review or approve step comes right after prepare, and nothing has been "
                + "pushed for a draft pull request to point at. A step that writes a commit must come before it."
        },
        {
            Workflow.WithReviewBlock(
                WorkflowStepsBuilder.OfKinds(RunStepKind.Prepare, RunStepKind.Approve, RunStepKind.Land)),
            "This list's first review or approve step comes right after prepare, and nothing has been "
                + "pushed for a draft pull request to point at. A step that writes a commit must come before it."
        },
        {
            Backwards(),
            "This list's steps move backwards on the board: a step's stage must never come before the "
                + "stage of the step before it, so a run only ever moves forward."
        },
        {
            LandInReview(),
            "A run's last step must sit in the Delivery stage, because that is where the board shows a finished run."
        },
        {
            Workflow.WithReviewBlock(
                WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Check, RunStepKind.Land)),
            "The review block reviews a change: put an Edit step before it."
        },
        {
            EditInDelivery(),
            "This list's review block must sit in the Review stage: its Check and its Review are one "
                + "piece, after the change is made and before Land."
        },
    };

    public static TheoryData<RunStepKind[], int?> Boundaries => new()
    {
        { [RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land], 2 },
        { [RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review, RunStepKind.Land], 3 },
        { [RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Land], null },
        { [RunStepKind.Review, RunStepKind.Plan, RunStepKind.Land], 0 },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void Unrunnable_EachRefusal_ReturnsItsSentence(IReadOnlyList<WorkflowStep> list, string expected)
    {
        RunStartChecks.Unrunnable(list).ShouldBe(expected);
    }

    [Theory]
    [MemberData(nameof(Boundaries))]
    public void BoundaryIn_Kinds_ReturnsTheFirstGateOrNothing(RunStepKind[] kinds, int? expected)
    {
        RunStartChecks.BoundaryIn(kinds).ShouldBe(expected);
    }

    [Fact]
    public void BoundaryIn_StoredStepsWithAnOutsideCardGate_SkipsIt()
    {
        var steps = Stored(
            (RunStepKind.Prepare, RunStepOrigin.Workflow),
            (RunStepKind.Plan, RunStepOrigin.Workflow),
            (RunStepKind.Approve, RunStepOrigin.OutsideCard),
            (RunStepKind.Edit, RunStepOrigin.Workflow),
            (RunStepKind.Review, RunStepOrigin.Workflow),
            (RunStepKind.Land, RunStepOrigin.Workflow));

        RunStartChecks.BoundaryIn(steps).ShouldBe(4);
    }

    [Fact]
    public void BoundaryIn_StoredStepsWithOnlyAnOutsideCardGate_ReturnsNothing()
    {
        var steps = Stored(
            (RunStepKind.Prepare, RunStepOrigin.Workflow),
            (RunStepKind.Approve, RunStepOrigin.OutsideCard),
            (RunStepKind.Land, RunStepOrigin.Workflow));

        RunStartChecks.BoundaryIn(steps).ShouldBeNull();
    }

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

    private static IReadOnlyList<WorkflowStep> Backwards() =>
        WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Land)
            .Select((step, index) => index switch
            {
                1 => step with { Stage = RunStage.Review },
                2 => step with { Stage = RunStage.Implementation },
                _ => step,
            })
            .ToList();

    private static IReadOnlyList<WorkflowStep> LandInReview() =>
        WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Land)
            .Select((step, index) => index == 3 ? step with { Stage = RunStage.Review } : step)
            .ToList();

    private static IReadOnlyList<WorkflowStep> EditInDelivery() =>
        Workflow.WithReviewBlock(Workflow.Default.Steps
            .Select(step => step.Kind == RunStepKind.Edit ? step with { Stage = RunStage.Delivery } : step)
            .ToList());

    private static IReadOnlyList<RunStep> Stored(params (RunStepKind Kind, RunStepOrigin Origin)[] steps) =>
        Workflow.NewSteps(steps.Select(step => new WorkflowStep
        {
            Kind = step.Kind,
            Name = step.Kind.ToString(),
            Performer = Workflow.PerformerOf(step.Kind),
        }))
            .Select((step, index) => step with { Origin = steps[index].Origin })
            .ToList();
}
