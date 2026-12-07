using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

/// <summary>
/// The list a new run copies.
/// </summary>
/// <remarks>
/// Review rounds are no longer a setting that adds steps here (ADR-008): the list has one Review,
/// directly after the Check, and that Review carries the bound its loop runs to.
/// </remarks>
public sealed class DefaultWorkflowSourceTests
{
    [Fact]
    public void Steps_Always_ReturnsPrepareToLandWithTheCheckAndReviewAsOneBlock()
    {
        var steps = new DefaultWorkflowSource().Steps();

        steps.Select(step => (step.Kind, step.Name, step.Performer)).ShouldBe(new[]
        {
            (RunStepKind.Prepare, "Prepare", RunPerformer.Tool),
            (RunStepKind.Plan, "Plan", RunPerformer.Agent),
            (RunStepKind.Edit, "Edit", RunPerformer.Agent),
            (RunStepKind.Check, "Check", RunPerformer.Agent),
            (RunStepKind.Review, "Review", RunPerformer.Agent),
            (RunStepKind.Land, "Land", RunPerformer.Tool),
        });
    }

    [Fact]
    public void Steps_Always_ReviewCarriesABoundOfFive()
    {
        var steps = new DefaultWorkflowSource().Steps();

        // Five is the owner's upper bound, and only the Review carries one: no other step starts
        // a loop.
        steps.Select(step => step.MaxFixes).ShouldBe([null, null, null, null, 5, null]);
    }

    [Fact]
    public void Steps_Always_ComeBackUnchangedAsTheReviewBlockReadsThem()
    {
        var steps = new DefaultWorkflowSource().Steps();

        Workflow.WithReviewBlock(steps).ShouldBe(steps);
    }
}
