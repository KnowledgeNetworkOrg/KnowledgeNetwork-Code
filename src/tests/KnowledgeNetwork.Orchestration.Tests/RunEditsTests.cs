using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Small edits to a run's steps, each addressed by position.
/// </summary>
public sealed class RunEditsTests
{
    [Fact]
    public void WithStep_TwoStepsShareName_ChangesOnlyThatPosition()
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

        var edited = run.WithStep(2, step => step with { State = RunStepState.Succeeded, Detail = "The second one." });

        Assert.Equal(RunStepState.Waiting, edited.Steps[1].State);
        Assert.Null(edited.Steps[1].Detail);
        Assert.Equal(RunStepState.Succeeded, edited.Steps[2].State);
        Assert.Equal("The second one.", edited.Steps[2].Detail);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void WithStep_PositionOutsideList_Throws(int position)
    {
        var run = NewRun();

        Assert.Throws<ArgumentOutOfRangeException>(() => run.WithStep(position, step => step with { Detail = "nowhere" }));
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
    [InlineData(6)]
    public void Waiting_PositionOutsideList_Throws(int position)
    {
        var run = NewRun();

        Assert.Throws<ArgumentOutOfRangeException>(() => run.Waiting(position));
    }

    [Fact]
    public void InsertingAfter_Position_PutsStepsDirectlyAfterItInTheStage()
    {
        // Nothing before the new steps moves, because finished work is addressed by position; and
        // the stage is the one given, whatever the kind's own default would have been.
        var run = NewRun().Succeeded(3, "Reviewed the change: REVISE.");

        var edited = run.InsertingAfter(3, RunStage.Review,
        [
            new() { Name = "Fix", Kind = RunStepKind.Edit, Performer = RunPerformer.Agent },
            new() { Name = "Review", Kind = RunStepKind.Review, Performer = RunPerformer.Agent },
        ]);

        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Review", "Fix", "Review", "Check", "Land"],
            edited.Steps.Select(step => step.Name));

        Assert.Equal(run.Steps[3], edited.Steps[3]);
        Assert.Equal(RunStage.Review, edited.Steps[4].Stage);
        Assert.Equal(RunStage.Review, edited.Steps[5].Stage);
        Assert.Equal(RunStepState.Waiting, edited.Steps[4].State);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void InsertingAfter_PositionOutsideList_Throws(int position)
    {
        var run = NewRun();

        Assert.Throws<ArgumentOutOfRangeException>(() => run.InsertingAfter(position, RunStage.Review, []));
    }

    [Fact]
    public void InsertingAfter_StepsWithOriginAndRound_KeepsThem()
    {
        var run = NewRun();

        var edited = run.InsertingAfter(3, RunStage.Review,
        [
            Step("Fix", RunStepKind.Edit, RunStepOrigin.CheckLoop, 2),
        ]);

        Assert.Equal(RunStepOrigin.CheckLoop, edited.Steps[4].Origin);
        Assert.Equal(2, edited.Steps[4].Round);
    }

    [Fact]
    public void RemovingLoopStepsAfter_WorkflowReviewAfterThePause_KeepsIt()
    {
        // Accept at the first of two workflow Reviews must not drop the second (#183 §4).
        var run = Paused(Step("Review", RunStepKind.Review, RunStepOrigin.Workflow, null));

        var edited = run.RemovingLoopStepsAfter(4);

        Assert.Equal(run.Steps, edited.Steps);
    }

    [Fact]
    public void RemovingLoopStepsAfter_StepsOfThePausesOrigin_DropsThem()
    {
        var run = Paused(
            Step("Fix", RunStepKind.Edit, RunStepOrigin.ReviewLoop, 2),
            Step("Review", RunStepKind.Review, RunStepOrigin.ReviewLoop, 2));

        var edited = run.RemovingLoopStepsAfter(4);

        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Review", "Decide", "Check", "Land"],
            edited.Steps.Select(step => step.Name));
    }

    [Fact]
    public void RemovingLoopStepsAfter_FirstStepOfAnotherOrigin_StopsThere()
    {
        // Only the loop's steps queued directly behind the pause go; a later one belongs to whatever
        // comes after the workflow step between them.
        var run = Paused(
            Step("Review", RunStepKind.Review, RunStepOrigin.ReviewLoop, 2),
            Step("Review", RunStepKind.Review, RunStepOrigin.Workflow, null),
            Step("Fix", RunStepKind.Edit, RunStepOrigin.ReviewLoop, 1));

        var edited = run.RemovingLoopStepsAfter(4);

        Assert.Equal([.. run.Steps.Take(5), .. run.Steps.Skip(6)], edited.Steps);
    }

    [Fact]
    public void RemovingLoopStepsAfter_StepOfAnotherLoopAfterThePause_KeepsIt()
    {
        var run = Paused(
            Step("Fix", RunStepKind.Edit, RunStepOrigin.CheckLoop, 1),
            Step("Review", RunStepKind.Review, RunStepOrigin.ReviewLoop, 2));

        var edited = run.RemovingLoopStepsAfter(4);

        Assert.Equal(run.Steps, edited.Steps);
    }

    [Fact]
    public void RemovingLoopStepsAfter_PauseIsAWorkflowStep_DropsNothing()
    {
        // The step there is not a pause, so nothing after it is dropped — otherwise every workflow
        // step after that position would go.
        var run = NewRun();

        var edited = run.RemovingLoopStepsAfter(1);

        Assert.Equal(run.Steps, edited.Steps);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void RemovingLoopStepsAfter_PositionOutsideList_Throws(int position)
    {
        var run = NewRun();

        Assert.Throws<ArgumentOutOfRangeException>(() => run.RemovingLoopStepsAfter(position));
    }

    /// <summary>
    /// Prepare, Plan, Edit, Review, a review loop's pause at round 1 (position 4), then the steps
    /// given, then Check and Land.
    /// </summary>
    private static Run Paused(params RunStep[] after) => NewRun() with
    {
        Steps =
        [
            Step("Prepare", RunStepKind.Prepare, RunStepOrigin.Workflow, null),
            Step("Plan", RunStepKind.Plan, RunStepOrigin.Workflow, null),
            Step("Edit", RunStepKind.Edit, RunStepOrigin.Workflow, null),
            Step("Review", RunStepKind.Review, RunStepOrigin.Workflow, null),
            Step("Decide", RunStepKind.Approve, RunStepOrigin.ReviewLoop, 1),
            .. after,
            Step("Check", RunStepKind.Check, RunStepOrigin.Workflow, null),
            Step("Land", RunStepKind.Land, RunStepOrigin.Workflow, null),
        ],
    };

    private static RunStep Step(string name, RunStepKind kind, RunStepOrigin origin, int? round) => new()
    {
        Name = name,
        Kind = kind,
        Performer = kind is RunStepKind.Approve ? RunPerformer.Person : RunPerformer.Agent,
        Origin = origin,
        Round = round,
    };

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
