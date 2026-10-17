using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.RunModel;

/// <summary>
/// The list of steps a run is made from, and the stage each step is given.
/// </summary>
public sealed class WorkflowTests
{
    [Fact]
    public void Default_Always_NamesAndPerformersFollowKind()
    {
        Workflow.Default.Steps.Select(step => step.Name).ShouldBe(["Prepare", "Plan", "Edit", "Review", "Check", "Land"]);

        foreach (var step in Workflow.Default.Steps)
        {
            step.Name.ShouldBe(step.Kind.ToString());
            step.Performer.ShouldBe(Workflow.PerformerOf(step.Kind));
        }

        Workflow.PerformerOf(RunStepKind.Review).ShouldBe(RunPerformer.Agent);
        Workflow.PerformerOf(RunStepKind.Approve).ShouldBe(RunPerformer.Person);
    }

    [Fact]
    public void PerformerOf_Approve_ReturnsPerson()
    {
        // The gate: a run stops at an approve step and waits until a person answers, and the
        // machine never answers its own gate. The word arrived with the approval kind (#145).
        Workflow.PerformerOf(RunStepKind.Approve).ShouldBe(RunPerformer.Person);
    }

    [Fact]
    public void NewSteps_Always_NumbersStepsFromOneInListOrder()
    {
        // A run's steps take their identities here when it copies its workflow (#373).
        Workflow.Default.NewSteps().Select(step => step.Id).ShouldBe([1, 2, 3, 4, 5, 6]);
    }

    [Fact]
    public void NewSteps_DefaultList_GivesDefaultStages()
    {
        Workflow.Default.NewSteps().Select(step => step.Stage).ShouldBe([RunStage.Plan, RunStage.Plan, RunStage.Implementation, RunStage.Review, RunStage.Review, RunStage.Delivery]);
    }

    [Fact]
    public void NewSteps_StepNamesAgentAndModel_KeepsThem()
    {
        var steps = Workflow.NewSteps(
        [
            new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
            new()
            {
                Kind = RunStepKind.Plan,
                Name = "Plan",
                Performer = RunPerformer.Agent,
                Agent = "opencode",
                Model = "opencode/deepseek-v4-flash-vision-exp",
            },
            new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
        ]);

        steps[1].Agent.ShouldBe("opencode");
        steps[1].Model.ShouldBe("opencode/deepseek-v4-flash-vision-exp");
        steps[0].Agent.ShouldBeNull();
    }

    [Fact]
    public void NewSteps_StepAgentHasSurroundingWhitespace_TrimsIt()
    {
        // StartAsync validates the trimmed name, so the run must store the trimmed one; otherwise a
        // padded name passes start-up and is then refused by a lookup that never trims.
        var steps = Workflow.NewSteps(
        [
            new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
            new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Agent = "  opencode  ", Model = " opus " },
            new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
        ]);

        steps[1].Agent.ShouldBe("opencode");
        steps[1].Model.ShouldBe("opus");
    }

    [Fact]
    public void NewSteps_StepAgentIsBlank_LeavesItNull()
    {
        var steps = Workflow.NewSteps(
        [
            new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
            new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Agent = "   " },
            new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
        ]);

        steps[1].Agent.ShouldBeNull();
    }

    [Fact]
    public void NewSteps_ReviewRound_KeepsEditAndCheckInReviewStage()
    {
        var steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Review,
            RunStepKind.Edit,
            RunStepKind.Check,
            RunStepKind.Review,
            RunStepKind.Edit,
            RunStepKind.Check,
            RunStepKind.Land));

        steps.Select(step => step.Stage).ShouldBe([
            RunStage.Plan,
            RunStage.Plan,
            RunStage.PlanReview,
            RunStage.Implementation,
            RunStage.Implementation,
            RunStage.Review,
            RunStage.Review,
            RunStage.Review,
            RunStage.Delivery,
        ]);
    }

    [Fact]
    public void NewSteps_GivenStageNotEarlier_KeepsIt()
    {
        var kinds = WorkflowStepsBuilder.OfKinds(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land);

        var withGivenStage = kinds
            .Select((step, index) => index == 2 ? step with { Stage = RunStage.Review } : step)
            .ToList();

        var steps = Workflow.NewSteps(withGivenStage);

        steps[2].Stage.ShouldBe(RunStage.Review);

        // The step after an explicitly given stage still takes it as "the step before", so Check
        // is carried along to Review rather than dropping back to Implementation.
        steps[3].Stage.ShouldBe(RunStage.Review);
    }
}
