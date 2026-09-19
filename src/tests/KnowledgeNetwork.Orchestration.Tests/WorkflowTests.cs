using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The list of steps a run is made from, and the stage each step is given.
/// </summary>
public sealed class WorkflowTests
{
    [Fact]
    public void Default_Always_NamesAndPerformersFollowKind()
    {
        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Check", "Land"],
            Workflow.Default.Steps.Select(step => step.Name));

        Assert.All(Workflow.Default.Steps, step =>
        {
            Assert.Equal(step.Kind.ToString(), step.Name);
            Assert.Equal(Workflow.PerformerOf(step.Kind), step.Performer);
        });

        Assert.Equal(RunPerformer.Agent, Workflow.PerformerOf(RunStepKind.Review));
        Assert.Null(Workflow.PerformerOf(RunStepKind.Approve));
    }

    [Fact]
    public void NewSteps_DefaultList_GivesDefaultStages()
    {
        Assert.Equal(
            [RunStage.Plan, RunStage.Plan, RunStage.Implementation, RunStage.Implementation, RunStage.Land],
            Workflow.Default.NewSteps().Select(step => step.Stage));
    }

    [Fact]
    public void NewSteps_ReviewRound_KeepsEditAndCheckInReviewStage()
    {
        var steps = Workflow.NewSteps(AgentStepRunnerTests.Kinds(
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
                RunStage.Land,
            ],
            steps.Select(step => step.Stage));
    }

    [Fact]
    public void NewSteps_GivenStageNotEarlier_KeepsIt()
    {
        var kinds = AgentStepRunnerTests.Kinds(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land);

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
