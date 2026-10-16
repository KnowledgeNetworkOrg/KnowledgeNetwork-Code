using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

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
    public void InsertingAfter_Always_GivesTheRunsNextIdsAndAdvancesNextStepId()
    {
        // The identity is given here, from the run's own next number, and nowhere else (#373).
        var run = NewRun() with { NextStepId = 12 };

        var edited = run.InsertingAfter(3, RunStage.Review,
        [
            Step("Fix", RunStepKind.Edit, RunStepOrigin.ReviewLoop, 2),
            Step("Review", RunStepKind.Review, RunStepOrigin.ReviewLoop, 2),
        ]);

        Assert.Equal([1, 2, 3, 4, 12, 13, 5, 6], edited.Steps.Select(step => step.Id));
        Assert.Equal(14, edited.NextStepId);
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
    public void Applying_AnAnswerDropAndNewSteps_DoesThemInOrder()
    {
        // The new steps carry the decision's own origin, so dropping after inserting would drop them.
        var run = AtADecision(Step("Review", RunStepKind.Review, RunStepOrigin.ReviewLoop, 1));

        var applied = run.Applying(new LoopChange
        {
            InsertAfterPosition = 4,
            StepCountWhenDecided = run.Steps.Count,
            KindAtInsertPosition = RunStepKind.Approve,
            Stage = RunStage.Review,
            Answer = DecideAnswer.ContinueWithFeedback,
            DropsTheLoopsWaitingSteps = true,
            Added =
            [
                Step("Fix", RunStepKind.Edit, RunStepOrigin.ReviewLoop, 2),
                Step("Review", RunStepKind.Review, RunStepOrigin.ReviewLoop, 2),
            ],
        });

        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Review", "Decide", "Fix", "Review", "Check", "Land"],
            applied.Steps.Select(step => step.Name));
        Assert.Equal(DecideAnswer.ContinueWithFeedback, applied.Steps[4].Decision);
        Assert.Equal([2, 2], applied.Steps.Skip(5).Take(2).Select(step => step.Round));
        Assert.All(applied.Steps.Skip(5).Take(2), step => Assert.Equal(RunStage.Review, step.Stage));
    }

    [Fact]
    public void Applying_AddedSteps_AreDrawnUnderTheChangesStage()
    {
        // A Resolve follows a Check of the review stage yet belongs to Delivery; the neighbour's
        // stage would misplace it.
        var run = NewRun();

        var applied = run.Applying(new LoopChange
        {
            InsertAfterPosition = 4,
            StepCountWhenDecided = run.Steps.Count,
            KindAtInsertPosition = RunStepKind.Check,
            Stage = RunStage.Delivery,
            Added = [Step("Resolve", RunStepKind.Edit, RunStepOrigin.LandLoop, 1)],
        });

        Assert.Equal(RunStage.Delivery, applied.Steps[5].Stage);
        Assert.Equal(run.Steps.Count + 1, applied.Steps.Count);
    }

    [Fact]
    public void Applying_AChangeThatAddsADecision_InsertsItUnreached()
    {
        // The walk marks the decision reached only once the pull request shows why the run stopped,
        // so applying the change leaves it unreached (#194).
        var run = NewRun();

        var applied = run.Applying(new LoopChange
        {
            InsertAfterPosition = 3,
            StepCountWhenDecided = run.Steps.Count,
            KindAtInsertPosition = RunStepKind.Review,
            Stage = RunStage.Review,
            AddsADecision = true,
            Added = [Step("Decide", RunStepKind.Approve, RunStepOrigin.ReviewLoop, 0)],
        });

        Assert.Equal(RunStepState.Waiting, applied.Steps[4].State);
        Assert.Null(applied.Steps[4].StartedAt);
    }

    [Fact]
    public void Applying_AnAnswerWithNoStepsToAdd_RecordsItAndAddsNothing()
    {
        // The answer must be stored even when nothing is added, or a retried run would act as if it
        // were not given.
        var run = AtADecision(Step("Fix", RunStepKind.Edit, RunStepOrigin.CheckLoop, 1));

        var applied = run.Applying(new LoopChange
        {
            InsertAfterPosition = 4,
            StepCountWhenDecided = run.Steps.Count,
            KindAtInsertPosition = RunStepKind.Approve,
            Stage = RunStage.Review,
            Answer = DecideAnswer.ContinueWithoutResolution,
        });

        Assert.Equal(DecideAnswer.ContinueWithoutResolution, applied.Steps[4].Decision);
        Assert.Equal(run.Steps.Select(step => step.Name), applied.Steps.Select(step => step.Name));
    }

    [Fact]
    public void Applying_RunWithAnotherStepCount_Throws()
    {
        // The change was decided on a list that has since changed, so its position would point at
        // another step.
        var run = NewRun();

        var change = new LoopChange
        {
            InsertAfterPosition = 3,
            StepCountWhenDecided = run.Steps.Count + 1,
            KindAtInsertPosition = RunStepKind.Review,
            Stage = RunStage.Review,
        };

        Assert.Throws<InvalidOperationException>(() => run.Applying(change));
    }

    [Fact]
    public void Applying_StepAtThePositionOfAnotherKind_Throws()
    {
        // A change aimed at a step of another kind was decided on another list, and would insert
        // after or answer the wrong step.
        var run = NewRun();

        var change = new LoopChange
        {
            InsertAfterPosition = 3,
            StepCountWhenDecided = run.Steps.Count,
            KindAtInsertPosition = RunStepKind.Check,
            Stage = RunStage.Review,
        };

        Assert.Throws<InvalidOperationException>(() => run.Applying(change));
    }

    [Fact]
    public void RemovingLoopStepsAfter_WorkflowReviewAfterTheDecision_KeepsIt()
    {
        // Continue without resolution at the first of two workflow Reviews must not drop the second
        // (#183 §4).
        var run = AtADecision(Step("Review", RunStepKind.Review, RunStepOrigin.Workflow, null));

        var edited = run.RemovingLoopStepsAfter(4);

        Assert.Equal(run.Steps, edited.Steps);
    }

    [Fact]
    public void RemovingLoopStepsAfter_StepsOfTheDecisionsOrigin_DropsThem()
    {
        var run = AtADecision(
            Step("Fix", RunStepKind.Edit, RunStepOrigin.ReviewLoop, 2),
            Step("Review", RunStepKind.Review, RunStepOrigin.ReviewLoop, 2));

        var edited = run.RemovingLoopStepsAfter(4);

        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Review", "Decide", "Check", "Land"],
            edited.Steps.Select(step => step.Name));

        // The run keeps what it dropped, as it was, in the order dropped (#373).
        Assert.Equal([run.Steps[5], run.Steps[6]], edited.DroppedSteps);
    }

    [Fact]
    public void RemovingLoopStepsAfter_FirstStepOfAnotherOrigin_StopsThere()
    {
        // Only the loop's steps queued directly behind the decision go; a later one belongs to whatever
        // comes after the workflow step between them.
        var run = AtADecision(
            Step("Review", RunStepKind.Review, RunStepOrigin.ReviewLoop, 2),
            Step("Review", RunStepKind.Review, RunStepOrigin.Workflow, null),
            Step("Fix", RunStepKind.Edit, RunStepOrigin.ReviewLoop, 1));

        var edited = run.RemovingLoopStepsAfter(4);

        Assert.Equal([.. run.Steps.Take(5), .. run.Steps.Skip(6)], edited.Steps);
    }

    [Fact]
    public void RemovingLoopStepsAfter_StepOfAnotherLoopAfterTheDecision_KeepsIt()
    {
        var run = AtADecision(
            Step("Fix", RunStepKind.Edit, RunStepOrigin.CheckLoop, 1),
            Step("Review", RunStepKind.Review, RunStepOrigin.ReviewLoop, 2));

        var edited = run.RemovingLoopStepsAfter(4);

        Assert.Equal(run.Steps, edited.Steps);
    }

    [Fact]
    public void RemovingLoopStepsAfter_StepIsNotADecision_DropsNothing()
    {
        // The step there is not a decision, so nothing after it is dropped — otherwise every workflow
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
    /// Prepare, Plan, Edit, Review, a review loop's decision at round 1 (position 4), then the steps
    /// given, then Check and Land.
    /// </summary>
    private static Run AtADecision(params RunStep[] after) => NewRun() with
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
