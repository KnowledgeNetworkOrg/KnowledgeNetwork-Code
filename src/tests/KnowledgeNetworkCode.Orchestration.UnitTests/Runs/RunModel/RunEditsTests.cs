using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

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
                StepBuilder.Prepare().Build(),
                StepBuilder.Edit().Build(),
                StepBuilder.Edit().Build(),
                StepBuilder.Land().Build(),
            ],
        };

        var edited = run.WithStep(2, step => step with { State = RunStepState.Succeeded, Detail = "The second one." });

        edited.Steps[1].State.ShouldBe(RunStepState.Waiting);
        edited.Steps[1].Detail.ShouldBeNull();
        edited.Steps[2].State.ShouldBe(RunStepState.Succeeded);
        edited.Steps[2].Detail.ShouldBe("The second one.");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void WithStep_PositionOutsideList_Throws(int position)
    {
        var run = NewRun();

        Should.Throw<ArgumentOutOfRangeException>(() => run.WithStep(position, step => step with { Detail = "nowhere" })).ShouldBeOfType<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Waiting_Always_StartsTheStepAndLeavesItWaiting()
    {
        // A run sitting at a person's step is idle rather than working: nobody is working on it.
        // Marking the wait began is all this records, so the person can see how long it sat there.
        var run = NewRun().Waiting(1, DateTimeOffset.UtcNow);

        run.Steps[1].State.ShouldBe(RunStepState.Waiting);
        run.Steps[1].StartedAt.ShouldNotBeNull();
        run.Steps[1].FinishedAt.ShouldBeNull();
        run.Steps[0].State.ShouldBe(RunStepState.Waiting);
    }

    [Fact]
    public void Waiting_Always_WritesTheTimeItIsGiven()
    {
        var now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        var run = NewRun().Waiting(1, now);

        run.Steps[1].StartedAt.ShouldBe(now);
    }

    [Fact]
    public void Cancelled_Always_WritesTheTimeItIsGiven()
    {
        var now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        var run = NewRun().Cancelled(1, RunEdits.CancelledByAPerson, now);

        run.Steps[1].State.ShouldBe(RunStepState.Cancelled);
        run.Steps[1].FinishedAt.ShouldBe(now);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void Waiting_PositionOutsideList_Throws(int position)
    {
        var run = NewRun();

        Should.Throw<ArgumentOutOfRangeException>(() => run.Waiting(position, DateTimeOffset.UtcNow)).ShouldBeOfType<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void InsertingAfter_Position_PutsStepsDirectlyAfterItInTheStage()
    {
        // Nothing before the new steps moves, because finished work is addressed by position; and
        // the stage is the one given, whatever the kind's own default would have been.
        var run = NewRun().Succeeded(3, "Reviewed the change: REVISE.");

        var edited = run.InsertingAfter(3, RunStage.Review,
        [
            StepBuilder.Edit().Named("Fix").Build(),
            StepBuilder.Review().Build(),
        ]);

        edited.Steps.Select(step => step.Name).ShouldBe(["Prepare", "Plan", "Edit", "Review", "Fix", "Review", "Check", "Land"]);

        edited.Steps[3].ShouldBe(run.Steps[3]);
        edited.Steps[4].Stage.ShouldBe(RunStage.Review);
        edited.Steps[5].Stage.ShouldBe(RunStage.Review);
        edited.Steps[4].State.ShouldBe(RunStepState.Waiting);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void InsertingAfter_PositionOutsideList_Throws(int position)
    {
        var run = NewRun();

        Should.Throw<ArgumentOutOfRangeException>(() => run.InsertingAfter(position, RunStage.Review, [])).ShouldBeOfType<ArgumentOutOfRangeException>();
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

        edited.Steps.Select(step => step.Id).ShouldBe([1, 2, 3, 4, 12, 13, 5, 6]);
        edited.NextStepId.ShouldBe(14);
    }

    [Fact]
    public void InsertingAfter_StepsWithOriginAndRound_KeepsThem()
    {
        var run = NewRun();

        var edited = run.InsertingAfter(3, RunStage.Review,
        [
            Step("Fix", RunStepKind.Edit, RunStepOrigin.LandLoop, 2),
        ]);

        edited.Steps[4].Origin.ShouldBe(RunStepOrigin.LandLoop);
        edited.Steps[4].Round.ShouldBe(2);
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

        applied.Steps.Select(step => step.Name).ShouldBe(["Prepare", "Plan", "Edit", "Review", "Decide", "Fix", "Review", "Check", "Land"]);
        applied.Steps[4].Decision.ShouldBe(DecideAnswer.ContinueWithFeedback);
        applied.Steps.Skip(5).Take(2).Select(step => step.Round).ShouldBe([2, 2]);
        applied.Steps.Skip(5).Take(2).ShouldAllBe(step => step.Stage == RunStage.Review);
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

        applied.Steps[5].Stage.ShouldBe(RunStage.Delivery);
        applied.Steps.Count.ShouldBe(run.Steps.Count + 1);
    }

    [Fact]
    public void Applying_AChangeThatAddsADecision_InsertsItUnreached()
    {
        // Applying leaves the decision unreached. The caller that knows the run stands at it marks
        // it reached when it writes the change (a judge's pause does, #738); a decision a loop adds
        // during the walk still waits for the pull request to catch up (#194).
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

        applied.Steps[4].State.ShouldBe(RunStepState.Waiting);
        applied.Steps[4].StartedAt.ShouldBeNull();
    }

    [Fact]
    public void Applying_AnAnswerWithNoStepsToAdd_RecordsItAndAddsNothing()
    {
        // The answer must be stored even when nothing is added, or a retried run would act as if it
        // were not given.
        var run = AtADecision(Step("Fix", RunStepKind.Edit, RunStepOrigin.LandLoop, 1));

        var applied = run.Applying(new LoopChange
        {
            InsertAfterPosition = 4,
            StepCountWhenDecided = run.Steps.Count,
            KindAtInsertPosition = RunStepKind.Approve,
            Stage = RunStage.Review,
            Answer = DecideAnswer.ContinueWithoutResolution,
        });

        applied.Steps[4].Decision.ShouldBe(DecideAnswer.ContinueWithoutResolution);
        applied.Steps.Select(step => step.Name).ShouldBe(run.Steps.Select(step => step.Name));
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

        Should.Throw<InvalidOperationException>(() => run.Applying(change)).ShouldBeOfType<InvalidOperationException>();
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

        Should.Throw<InvalidOperationException>(() => run.Applying(change)).ShouldBeOfType<InvalidOperationException>();
    }

    [Fact]
    public void RemovingLoopStepsAfter_WorkflowReviewAfterTheDecision_KeepsIt()
    {
        // Continue without resolution at the first of two workflow Reviews must not drop the second
        // (#183 §4).
        var run = AtADecision(Step("Review", RunStepKind.Review, RunStepOrigin.Workflow, null));

        var edited = run.RemovingLoopStepsAfter(4);

        edited.Steps.ShouldBe(run.Steps);
    }

    [Fact]
    public void RemovingLoopStepsAfter_StepsOfTheDecisionsOrigin_DropsThem()
    {
        var run = AtADecision(
            Step("Fix", RunStepKind.Edit, RunStepOrigin.ReviewLoop, 2),
            Step("Review", RunStepKind.Review, RunStepOrigin.ReviewLoop, 2));

        var edited = run.RemovingLoopStepsAfter(4);

        edited.Steps.Select(step => step.Name).ShouldBe(["Prepare", "Plan", "Edit", "Review", "Decide", "Check", "Land"]);

        // The run keeps what it dropped, as it was, in the order dropped (#373).
        edited.DroppedSteps.ShouldBe([run.Steps[5], run.Steps[6]]);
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

        edited.Steps.ShouldBe([.. run.Steps.Take(5), .. run.Steps.Skip(6)]);
    }

    [Fact]
    public void RemovingLoopStepsAfter_StepOfAnotherLoopAfterTheDecision_KeepsIt()
    {
        var run = AtADecision(
            Step("Fix", RunStepKind.Edit, RunStepOrigin.LandLoop, 1),
            Step("Review", RunStepKind.Review, RunStepOrigin.ReviewLoop, 2));

        var edited = run.RemovingLoopStepsAfter(4);

        edited.Steps.ShouldBe(run.Steps);
    }

    [Fact]
    public void RemovingLoopStepsAfter_StepIsNotADecision_DropsNothing()
    {
        // The step there is not a decision, so nothing after it is dropped — otherwise every workflow
        // step after that position would go.
        var run = NewRun();

        var edited = run.RemovingLoopStepsAfter(1);

        edited.Steps.ShouldBe(run.Steps);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void RemovingLoopStepsAfter_PositionOutsideList_Throws(int position)
    {
        var run = NewRun();

        Should.Throw<ArgumentOutOfRangeException>(() => run.RemovingLoopStepsAfter(position)).ShouldBeOfType<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// Prepare, Plan, Edit, Review, a review loop's decision at round 1 (position 4), then the steps
    /// given, then Check and Land.
    /// </summary>
    /// <remarks>
    /// What follows the decision differs per test and the builders take a fixed list, so the list is
    /// assembled here.
    /// </remarks>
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

    [Fact]
    public void Recording_NewFindings_GetTheNextIdsInPressOrder()
    {
        var run = NewRun();

        var recorded = run.Recording(3, "abc", null, findings: new StepFindings
        {
            Reports =
            [
                Report(),
                Report(),
            ],
        });

        var ids = recorded.Steps[3].Findings!.Reports.Select(report => report.Id).ToList();

        ids.ShouldBe(["R0-1", "R0-2"]);
    }

    [Fact]
    public void Recording_CheckFailureReportedBefore_KeepsItsId()
    {
        var run = RunBuilder.WithSteps(StepBuilder.Check(), StepBuilder.Check()).Build();
        run = run.WithStep(0, step => step with
        {
            Findings = new StepFindings
            {
                Reports = [Report("C1-2", failure: "ReaderTests.Buffers")],
            },
        });

        var recorded = run.Recording(1, "abc", null, findings: new StepFindings
        {
            Reports = [Report(failure: "  ReaderTests.Buffers  ")],
        });

        var report = recorded.Steps[1].Findings!.Reports.ShouldHaveSingleItem();

        report.Id.ShouldBe("C1-2");
        report.RaisedAgain.ShouldBeTrue();
    }

    [Fact]
    public void Recording_NoFindings_LeavesTheStepsFindingsAlone()
    {
        var findings = new StepFindings { Reports = [Report("R1-9")] };
        var run = NewRun().WithStep(3, step => step with { Findings = findings });

        var recorded = run.Recording(3, "abc", null);

        recorded.Steps[3].Findings.ShouldBe(findings);
    }

    [Fact]
    public void Recording_AFlagAndTheCutoff_StoresThemOnTheStep()
    {
        var flag = new Flag { Category = "scope", Question = "Is this inside the card?" };

        var recorded = NewRun().Recording(3, "abc", null, flag: flag, endedAtNitCutoff: true).Steps[3];

        recorded.Flag.ShouldBe(flag);
        recorded.EndedAtNitCutoff.ShouldBeTrue();
    }

    [Fact]
    public void Recording_NothingNew_LeavesTheStoredFlagAndCutoffAlone()
    {
        var flag = new Flag { Category = "adr", Question = "May I change the record?" };
        var run = NewRun().WithStep(3, step => step with { Flag = flag, EndedAtNitCutoff = true });

        var recorded = run.Recording(3, "abc", null).Steps[3];

        recorded.Flag.ShouldBe(flag);
        recorded.EndedAtNitCutoff.ShouldBeTrue();
    }

    [Fact]
    public void Recording_AReviewWithNoFlag_StoresNoFlag()
    {
        var recorded = NewRun().Recording(3, "abc", null, flag: null, endedAtNitCutoff: false).Steps[3];

        recorded.Flag.ShouldBeNull();
        recorded.EndedAtNitCutoff.ShouldBeFalse();
    }

    [Fact]
    public void Unended_AnEndedReview_ReadsAsRunningWithNoEnding()
    {
        var started = DateTimeOffset.UtcNow;
        var run = NewRun().WithStep(3, step => step with
        {
            State = RunStepState.Succeeded,
            StartedAt = started,
            FinishedAt = started.AddMinutes(2),
            Detail = "Reviewed: REVISE.",
            Commit = "9f3b0cbdeadbeef0000000000000000000000000",
            RanWith = new StepRanWith { Program = "claude-code", Model = "claude-opus", Effort = "high" },
            ReviewVerdict = ReviewVerdict.Revise,
            Flag = new Flag { Category = "scope", Question = "Is this inside the card?" },
            EndedAtNitCutoff = true,
            Findings = new StepFindings { Reports = [Report("R1-1")] },
            FilesCommittedApart = ["notes.md"],
            Attempt = 2,
            SessionId = "session",
        });

        var unended = run.Unended(3).Steps[3];

        unended.State.ShouldBe(RunStepState.Running);
        unended.FinishedAt.ShouldBeNull();
        unended.Detail.ShouldBeNull();
        unended.Commit.ShouldBeNull();
        unended.RanWith.ShouldBeNull();
        unended.ReviewVerdict.ShouldBeNull();
        unended.Flag.ShouldBeNull();
        unended.EndedAtNitCutoff.ShouldBeFalse();
        unended.Findings.ShouldBeNull();
        unended.FilesCommittedApart.ShouldBeEmpty();

        // What the step is and when it began stay, so the page still says which step is running.
        unended.StartedAt.ShouldBe(started);
        unended.Attempt.ShouldBe(2);
        unended.Name.ShouldBe(run.Steps[3].Name);
    }

    [Fact]
    public void Unended_OneStep_LeavesTheOthersAsTheyWere()
    {
        var run = NewRun().Succeeded(2, "The change.").Succeeded(3, "The review.");

        var unended = run.Unended(3);

        unended.Steps[2].ShouldBe(run.Steps[2]);
        unended.Steps[3].Detail.ShouldBeNull();
        unended.Steps[4].ShouldBe(run.Steps[4]);
    }

    private static FindingReport Report(string? id = null, string? failure = null) => new()
    {
        Id = id,
        Bucket = FindingBucket.MustFix,
        What = "something is wrong",
        File = failure is null ? "src/Reader.cs" : null,
        Line = failure is null ? 2 : null,
        Breaks = failure is null ? "the card says so" : null,
        Failure = failure,
    };

    private static RunStep Step(string name, RunStepKind kind, RunStepOrigin origin, int? round) =>
        StepBuilder.Of(kind).Named(name).InsertedBy(origin, round).Build();

    private static Run NewRun() => RunBuilder.Usual().Build();

    [Fact]
    public void Waiting_AlreadyWaiting_KeepsTheFirstMoment()
    {
        // A judge's pause is marked reached as it is written, and the walk marks it again after the
        // pull request catches up. The second reach must not move the moment it began waiting.
        var run = NewRun().WithStep(1, step => step with { State = RunStepState.Waiting });
        var first = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var later = first.AddMinutes(5);

        var reached = run.Waiting(1, first);

        reached.Steps[1].StartedAt.ShouldBe(first);
        reached.Waiting(1, later).Steps[1].StartedAt.ShouldBe(first);
    }
}
