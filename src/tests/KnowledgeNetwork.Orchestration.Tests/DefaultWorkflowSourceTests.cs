using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Settings;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The list a new run copies, as the Review setting shapes it.
/// </summary>
/// <remarks>
/// The pair goes between the change and the check, which is the point of the card: the build and
/// tests must judge the fixed code. The list is built once per run, so a setting changed while
/// something is under way cannot rewrite that run.
/// </remarks>
public sealed class DefaultWorkflowSourceTests
{
    [Fact]
    public void Steps_ZeroRounds_ReturnsTheDefaultList()
    {
        Assert.Equal(Workflow.Default.Steps, Source(0).Steps());
    }

    [Fact]
    public void Steps_OneRound_AddsReviewAndFixBeforeCheck()
    {
        var steps = Source(1).Steps();

        Assert.Equal(
            new[]
            {
                (RunStepKind.Prepare, "Prepare", RunPerformer.Tool),
                (RunStepKind.Plan, "Plan", RunPerformer.Agent),
                (RunStepKind.Edit, "Edit", RunPerformer.Agent),
                (RunStepKind.Review, "Review", RunPerformer.Agent),
                (RunStepKind.Edit, "Fix", RunPerformer.Agent),
                (RunStepKind.Check, "Check", RunPerformer.Agent),
                (RunStepKind.Land, "Land", RunPerformer.Tool),
            },
            steps.Select(step => (step.Kind, step.Name, step.Performer)));
    }

    [Fact]
    public void Steps_TwoRounds_AddsTwoPairsBeforeCheck()
    {
        var steps = Source(2).Steps();

        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Review", "Fix", "Review", "Fix", "Check", "Land"],
            steps.Select(step => step.Name));
    }

    [Fact]
    public void Steps_RoundsBeyondTheCeiling_CapsAtTheCeiling()
    {
        // The settings file is a person's to hand-edit, and every round is two agent sessions, so
        // the ceiling holds here too rather than only in the API that refuses a bad save.
        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Review", "Fix", "Review", "Fix", "Review", "Fix", "Check", "Land"],
            Source(99).Steps().Select(step => step.Name));
    }

    private static DefaultWorkflowSource Source(int rounds) =>
        new(new FixedOptions<ReviewOptions>(new ReviewOptions { Rounds = rounds }));
}
