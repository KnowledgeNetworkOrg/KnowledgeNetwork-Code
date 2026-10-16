using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>
/// The list of steps a run is made from, and the stage each step is given.
/// </summary>
public sealed class WorkflowTests
{
    [Fact]
    public void Default_Always_NamesAndPerformersFollowKind()
    {
        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Review", "Check", "Land"],
            Workflow.Default.Steps.Select(step => step.Name));

        Assert.All(Workflow.Default.Steps, step =>
        {
            Assert.Equal(step.Kind.ToString(), step.Name);
            Assert.Equal(Workflow.PerformerOf(step.Kind), step.Performer);
        });

        Assert.Equal(RunPerformer.Agent, Workflow.PerformerOf(RunStepKind.Review));
        Assert.Equal(RunPerformer.Person, Workflow.PerformerOf(RunStepKind.Approve));
    }

    [Fact]
    public void PerformerOf_Approve_ReturnsPerson()
    {
        // The gate: a run stops at an approve step and waits until a person answers, and the
        // machine never answers its own gate. The word arrived with the approval kind (#145).
        Assert.Equal(RunPerformer.Person, Workflow.PerformerOf(RunStepKind.Approve));
    }

    [Fact]
    public void NewSteps_Always_NumbersStepsFromOneInListOrder()
    {
        // A run's steps take their identities here when it copies its workflow (#373).
        Assert.Equal([1, 2, 3, 4, 5, 6], Workflow.Default.NewSteps().Select(step => step.Id));
    }

    [Fact]
    public void NewSteps_DefaultList_GivesDefaultStages()
    {
        Assert.Equal(
            [RunStage.Plan, RunStage.Plan, RunStage.Implementation, RunStage.Review, RunStage.Review, RunStage.Delivery],
            Workflow.Default.NewSteps().Select(step => step.Stage));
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

        Assert.Equal("opencode", steps[1].Agent);
        Assert.Equal("opencode/deepseek-v4-flash-vision-exp", steps[1].Model);
        Assert.Null(steps[0].Agent);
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

        Assert.Equal("opencode", steps[1].Agent);
        Assert.Equal("opus", steps[1].Model);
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

        Assert.Null(steps[1].Agent);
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

        Assert.Equal(
            [
                RunStage.Plan,
                RunStage.Plan,
                RunStage.PlanReview,
                RunStage.Implementation,
                RunStage.Implementation,
                RunStage.Review,
                RunStage.Review,
                RunStage.Review,
                RunStage.Delivery,
            ],
            steps.Select(step => step.Stage));
    }

    [Fact]
    public void NewSteps_GivenStageNotEarlier_KeepsIt()
    {
        var kinds = WorkflowStepsBuilder.OfKinds(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land);

        var withGivenStage = kinds
            .Select((step, index) => index == 2 ? step with { Stage = RunStage.Review } : step)
            .ToList();

        var steps = Workflow.NewSteps(withGivenStage);

        Assert.Equal(RunStage.Review, steps[2].Stage);

        // The step after an explicitly given stage still takes it as "the step before", so Check
        // is carried along to Review rather than dropping back to Implementation.
        Assert.Equal(RunStage.Review, steps[3].Stage);
    }
}
