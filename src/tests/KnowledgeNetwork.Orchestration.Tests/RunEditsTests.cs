using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Small edits to a run's steps, each addressed by position.
/// </summary>
public sealed class RunEditsTests
{
    [Fact]
    public void Succeeded_TwoStepsShareName_ChangesOnlyThatPosition()
    {
        // Steps are addressed by position, because two steps in one run can share a name.
        var run = NewRun() with
        {
            Steps =
            [
                new() { Name = "Prepare", Kind = RunStepKind.Prepare, Performer = RunPerformer.Tool },
                new() { Name = "Edit", Kind = RunStepKind.Edit, Performer = RunPerformer.Agent },
                new() { Name = "Edit", Kind = RunStepKind.Edit, Performer = RunPerformer.Agent },
                new() { Name = "Land", Kind = RunStepKind.Land, Performer = RunPerformer.Tool },
            ],
        };

        var edited = run.Succeeded(2, "The second one.");

        Assert.Equal(RunStepState.Waiting, edited.Steps[1].State);
        Assert.Null(edited.Steps[1].Detail);
        Assert.Equal(RunStepState.Succeeded, edited.Steps[2].State);
        Assert.Equal("The second one.", edited.Steps[2].Detail);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    public void Succeeded_PositionOutsideList_Throws(int position)
    {
        var run = NewRun();

        Assert.Throws<ArgumentOutOfRangeException>(() => run.Succeeded(position, "nowhere"));
    }

    [Fact]
    public void SkipAfter_Position_LeavesItAndEarlierStepsAlone()
    {
        var run = NewRun().SkipAfter(1);

        Assert.Equal(RunStepState.Waiting, run.Steps[0].State);
        Assert.Equal(RunStepState.Waiting, run.Steps[1].State);
        Assert.All(run.Steps.Skip(2), step => Assert.Equal(RunStepState.Skipped, step.State));
    }

    [Fact]
    public void Waiting_Always_StartsTheStepAndLeavesItWaiting()
    {
        // A run sitting at a person's step is idle rather than working: nobody is working on it.
        // Marking the wait began is all this records, so the person can see how long it sat there.
        var run = NewRun().Waiting(1);

        Assert.Equal(RunStepState.Waiting, run.Steps[1].State);
        Assert.NotNull(run.Steps[1].StartedAt);
        Assert.Null(run.Steps[1].FinishedAt);
        Assert.Equal(RunStepState.Waiting, run.Steps[0].State);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    public void Waiting_PositionOutsideList_Throws(int position)
    {
        var run = NewRun();

        Assert.Throws<ArgumentOutOfRangeException>(() => run.Waiting(position));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    public void SkipAfter_PositionOutsideList_Throws(int position)
    {
        var run = NewRun();

        Assert.Throws<ArgumentOutOfRangeException>(() => run.SkipAfter(position));
    }

    private static Run NewRun() => new()
    {
        Id = "aaaaaaaa",
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
    };
}
