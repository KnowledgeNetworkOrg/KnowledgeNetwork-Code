using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.Coordination;

/// <summary>When a cancelled run may hold a pull request it never wrote down.</summary>
public sealed class DraftPullRequestUpkeepTests
{
    public static TheoryData<int, bool> AroundTheBoundary => new()
    {
        { 2, false },
        { 3, true },
        { 4, true },
    };

    [Theory]
    [MemberData(nameof(AroundTheBoundary))]
    public void MayHoldUnrecordedPullRequest_NoNumberAroundTheBoundary_OnlyFromTheBoundaryOn(
        int position, bool expected)
    {
        var run = RunBuilder.Usual().Build();

        DraftPullRequestUpkeep.MayHoldUnrecordedPullRequest(run, position).ShouldBe(expected);
    }

    [Fact]
    public void MayHoldUnrecordedPullRequest_RecordedNumber_ReturnsFalse()
    {
        var run = RunBuilder.Usual().OpeningPullRequest(50).Build();

        DraftPullRequestUpkeep.MayHoldUnrecordedPullRequest(run, 5).ShouldBeFalse();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void MayHoldUnrecordedPullRequest_NoBoundary_OnlyALaterAttempt(int lastAttempt, bool expected)
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(), StepBuilder.Plan(), StepBuilder.Edit(), StepBuilder.Land())
            .Build();

        run = run.WithStep(run.Steps.Count - 1, step => step with { Attempt = lastAttempt });

        DraftPullRequestUpkeep.MayHoldUnrecordedPullRequest(run, run.Steps.Count - 1).ShouldBe(expected);
    }
}
