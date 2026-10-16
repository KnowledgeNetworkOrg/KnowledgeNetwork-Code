using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>
/// The list a new run copies.
/// </summary>
/// <remarks>
/// Review rounds are no longer a setting that adds steps here (ADR-008): the list has one Review,
/// before the Check, and that Review carries the bound its loop runs to.
/// </remarks>
public sealed class DefaultWorkflowSourceTests
{
    [Fact]
    public void Steps_Always_ReturnsPrepareToLandWithOneReview()
    {
        var steps = new DefaultWorkflowSource().Steps();

        Assert.Equal(
            new[]
            {
                (RunStepKind.Prepare, "Prepare", RunPerformer.Tool),
                (RunStepKind.Plan, "Plan", RunPerformer.Agent),
                (RunStepKind.Edit, "Edit", RunPerformer.Agent),
                (RunStepKind.Review, "Review", RunPerformer.Agent),
                (RunStepKind.Check, "Check", RunPerformer.Agent),
                (RunStepKind.Land, "Land", RunPerformer.Tool),
            },
            steps.Select(step => (step.Kind, step.Name, step.Performer)));
    }

    [Fact]
    public void Steps_Always_ReviewCarriesABoundOfFive()
    {
        var steps = new DefaultWorkflowSource().Steps();

        // Five is the owner's upper bound, and only the Review carries one: no other step starts
        // a loop.
        Assert.Equal(
            [null, null, null, 5, null, null],
            steps.Select(step => step.MaxFixes));
    }
}
