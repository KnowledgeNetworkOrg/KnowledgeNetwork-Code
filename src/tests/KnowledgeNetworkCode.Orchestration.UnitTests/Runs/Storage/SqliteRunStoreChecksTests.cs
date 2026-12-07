using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.UnitTests.Support.Builders;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Storage;

/// <summary>
/// The rules <c>SqliteRunStore</c> decides about a run before it writes: each one proved on the
/// functions themselves, with no database in the way.
/// </summary>
public sealed class SqliteRunStoreChecksTests : SqliteRunStoreTestsBase
{
    [Fact]
    public void SameStates_NoStateMoved_IsTrue()
    {
        var before = Usual().Succeeded(0, "Copied.").Starting(1);
        var after = before.Waiting(5, DateTimeOffset.UtcNow);

        SqliteRunStore.SameStates(before, after).ShouldBeTrue();
    }

    [Fact]
    public void SameStates_AReachedStepChangesState_IsFalse()
    {
        var before = Usual().Succeeded(0, "Copied.");
        var after = before.WithStep(0, step => step with { State = RunStepState.FixRequested });

        SqliteRunStore.SameStates(before, after).ShouldBeFalse();
    }

    [Fact]
    public void SameStates_TheLastReachedStepMoves_IsFalse()
    {
        var before = Usual().Starting(1);
        var after = Usual().Starting(2);

        SqliteRunStore.SameStates(before, after).ShouldBeFalse();
    }

    [Fact]
    public void StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished_NoStepAddedOrDropped_IsTrue()
    {
        var before = Usual().Starting(1);
        var after = before.WithStep(1, step => step with { Detail = "Working." });

        SqliteRunStore.StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished(before, after).ShouldBeTrue();
    }

    [Fact]
    public void StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished_AddDirectlyAfterTheLastFinished_IsTrue()
    {
        var before = Usual().Starting(1);
        var after = before.InsertingAfter(1, RunStage.Plan, [LoopStep("Fix")]);

        SqliteRunStore.StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished(before, after).ShouldBeTrue();
    }

    [Fact]
    public void StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished_AddDeeperInTheWaitingTail_IsFalse()
    {
        var before = Usual().Starting(1);
        var after = before.InsertingAfter(2, RunStage.Plan, [LoopStep("Fix")]);

        SqliteRunStore.StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished(before, after).ShouldBeFalse();
    }

    [Fact]
    public void StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished_DropWaitingLoopStepDirectlyAfter_IsTrue()
    {
        var before = Usual().Succeeded(0, "Copied.").InsertingAfter(0, RunStage.Plan, [LoopStep("Fix")]);
        var after = Dropping(before, 1, 1);

        SqliteRunStore.StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished(before, after).ShouldBeTrue();
    }

    [Fact]
    public void StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished_AddAroundAKeptWaitingStep_IsFalse()
    {
        var before = Usual().Succeeded(0, "Copied.").InsertingAfter(0, RunStage.Plan, [LoopStep("Fix")]);

        var after = before with
        {
            Steps = [before.Steps[0], LoopStep("N"), before.Steps[1], LoopStep("M"), .. before.Steps.Skip(2)],
        };

        SqliteRunStore.StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished(before, after).ShouldBeFalse();
    }

    [Fact]
    public void DropsOnlyWaitingLoopSteps_DropWaitingLoopStep_IsTrue()
    {
        var before = Usual().Succeeded(0, "Copied.").InsertingAfter(0, RunStage.Plan, [LoopStep("Fix")]);
        var after = Dropping(before, 1, 1);

        SqliteRunStore.DropsOnlyWaitingLoopSteps(before, after).ShouldBeTrue();
    }

    [Fact]
    public void DropsOnlyWaitingLoopSteps_DropWorkflowStep_IsFalse()
    {
        var before = Usual().Succeeded(0, "Copied.");
        var after = Dropping(before, 2, 1);

        SqliteRunStore.DropsOnlyWaitingLoopSteps(before, after).ShouldBeFalse();
    }

    [Fact]
    public void DropsOnlyWaitingLoopSteps_DropALoopStepThatIsNotWaiting_IsFalse()
    {
        var before = Usual()
            .Succeeded(0, "Copied.")
            .InsertingAfter(0, RunStage.Plan, [LoopStep("Fix")])
            .WithStep(1, step => step with { State = RunStepState.Succeeded });

        var after = Dropping(before, 1, 1);

        SqliteRunStore.DropsOnlyWaitingLoopSteps(before, after).ShouldBeFalse();
    }

    [Fact]
    public void DropsOnlyWaitingLoopSteps_OnlyAddsSteps_IsTrue()
    {
        var before = Usual().Succeeded(0, "Copied.");
        var after = before.InsertingAfter(0, RunStage.Plan, [LoopStep("Fix")]);

        SqliteRunStore.DropsOnlyWaitingLoopSteps(before, after).ShouldBeTrue();
    }

    [Fact]
    public void FirstShapeDifference_SameLists_IsNull()
    {
        var run = Usual();

        SqliteRunStore.FirstShapeDifference(run.Steps, run.Steps.ToList()).ShouldBeNull();
    }

    [Fact]
    public void FirstShapeDifference_AReplacedStep_ReturnsItsPosition()
    {
        var before = Usual();
        var after = before.WithStep(2, step => step with { Name = "Changed" });

        SqliteRunStore.FirstShapeDifference(before.Steps, after.Steps).ShouldBe(2);
    }

    [Fact]
    public void FirstShapeDifference_AShorterList_ReturnsItsFirstMissingPosition()
    {
        var before = Usual();
        var after = before with { Steps = [.. before.Steps.Take(4)] };

        SqliteRunStore.FirstShapeDifference(before.Steps, after.Steps).ShouldBe(4);
    }

    [Fact]
    public void DroppedAfter_StepsRemovedAfterTheAnchor_ReturnsThem()
    {
        var before = Usual().Succeeded(0, "Copied.").InsertingAfter(0, RunStage.Plan, [LoopStep("Fix")]);
        var after = Dropping(before, 1, 1);

        SqliteRunStore.DroppedAfter(before, after, 0).Select(step => step.Name).ShouldBe(["Fix"]);
    }

    [Fact]
    public void DroppedAfter_NothingRemoved_IsEmpty()
    {
        var before = Usual().Succeeded(0, "Copied.");
        var after = before.WithStep(0, step => step with { Detail = "Copied again." });

        SqliteRunStore.DroppedAfter(before, after, 0).ShouldBeEmpty();
    }

    [Fact]
    public void StepListChanged_OnlyAFieldChanges_IsFalse()
    {
        var before = Usual().Succeeded(0, "Copied.");
        var after = before.WithStep(0, step => step with { Detail = "Copied again." });

        SqliteRunStore.StepListChanged(before, after).ShouldBeFalse();
    }

    [Fact]
    public void StepListChanged_AWaitingStepIsInserted_IsTrue()
    {
        var before = Usual().Succeeded(0, "Copied.");
        var after = before.InsertingAfter(0, RunStage.Plan, [LoopStep("Fix")]);

        SqliteRunStore.StepListChanged(before, after).ShouldBeTrue();
    }

    [Fact]
    public void BetweenSteps_NothingRunningAndNextNotStarted_IsTrue()
    {
        var run = Usual().Succeeded(0, "Copied.");

        SqliteRunStore.BetweenSteps(run).ShouldBeTrue();
    }

    [Fact]
    public void BetweenSteps_AReviewerOrAgentIsRunning_IsFalse()
    {
        var run = Usual().Succeeded(0, "Copied.").Starting(1);

        SqliteRunStore.BetweenSteps(run).ShouldBeFalse();
    }

    [Fact]
    public void BetweenSteps_TheNextStepWasReached_IsFalse()
    {
        var run = Usual().Succeeded(0, "Copied.").Waiting(1, DateTimeOffset.UtcNow);

        SqliteRunStore.BetweenSteps(run).ShouldBeFalse();
    }

    [Fact]
    public void BetweenSteps_EveryStepIsDone_IsTrue()
    {
        var run = Usual();
        var finished = run with
        {
            Steps = [.. run.Steps.Select(step => step with
            {
                State = RunStepState.Succeeded,
                FinishedAt = DateTimeOffset.UtcNow,
            })],
        };

        SqliteRunStore.BetweenSteps(finished).ShouldBeTrue();
    }

    [Fact]
    public void NewRunIdentityProblem_AProperlyNumberedRun_IsNull()
    {
        SqliteRunStore.NewRunIdentityProblem(Usual()).ShouldBeNull();
    }

    [Fact]
    public void NewRunIdentityProblem_RunHasDroppedSteps_SaysSo()
    {
        var run = Usual();

        SqliteRunStore.NewRunIdentityProblem(run with { DroppedSteps = [run.Steps[0]] })
            .ShouldBe("A new run cannot have dropped steps.");
    }

    [Fact]
    public void NewRunIdentityProblem_TwoStepsShareAnIdentity_SaysSo()
    {
        var run = Usual().WithStep(1, step => step with { Id = 1 });

        SqliteRunStore.NewRunIdentityProblem(run).ShouldBe("Two steps share the identity 1.");
    }

    [Fact]
    public void NewRunIdentityProblem_AStepHasNoIdentity_SaysSo()
    {
        var run = Usual().WithStep(2, step => step with { Id = 0 });

        SqliteRunStore.NewRunIdentityProblem(run)
            .ShouldBe("Every step has an identity of 1 or more, and the Edit step's is 0.");
    }

    [Fact]
    public void NewRunIdentityProblem_NextStepIdIsNotPastEveryStep_SaysSo()
    {
        var run = Usual() with { NextStepId = 6 };

        SqliteRunStore.NewRunIdentityProblem(run)
            .ShouldBe("The Land step's identity is 6, and the run's next one is 6, which must be past it.");
    }

    [Fact]
    public void IdentityProblem_NoIdentityChanges_IsNull()
    {
        var before = Usual().Succeeded(0, "Copied.");
        var after = before.InsertingAfter(0, RunStage.Plan, [LoopStep("Fix")]);

        SqliteRunStore.IdentityProblem(before, after).ShouldBeNull();
    }

    [Fact]
    public void IdentityProblem_NextStepIdLowers_SaysItOnlyRises()
    {
        var before = Usual();
        var after = before with { NextStepId = before.NextStepId - 1 };

        SqliteRunStore.IdentityProblem(before, after)
            .ShouldBe("A run's next step identity only rises, and this change takes it from 7 to 6.");
    }

    [Fact]
    public void IdentityProblem_AKeptStepChangesIdentity_SaysItKeepsItsIdentity()
    {
        var before = Usual();
        var after = before.WithStep(3, step => step with { Id = 9 }) with { NextStepId = 10 };

        SqliteRunStore.IdentityProblem(before, after)
            .ShouldBe("The Review step's identity is 4, and this change makes it 9. A step keeps its identity for good.");
    }

    [Fact]
    public void IdentityProblem_AnAddedStepTakesAnIdentityAlreadyGiven_SaysSo()
    {
        var before = Usual() with { NextStepId = 10 };

        var after = before with
        {
            Steps = [before.Steps[0], LoopStep("Extra") with { Id = 7 }, .. before.Steps.Skip(1)],
        };

        SqliteRunStore.IdentityProblem(before, after)
            .ShouldBe("The added Extra step has identity 7, which this run has already given. A new step takes the run's next one, 10.");
    }

    [Fact]
    public void IdentityProblem_ADroppedStepIsNotKeptAsDropped_SaysSo()
    {
        var before = Usual().Succeeded(0, "Copied.").InsertingAfter(0, RunStage.Plan, [LoopStep("Fix")]);

        var after = before with
        {
            Steps = [before.Steps[0], .. before.Steps.Skip(2)],
        };

        SqliteRunStore.IdentityProblem(before, after)
            .ShouldBe("A step that leaves the list joins the run's dropped steps as it was, and a step dropped earlier stays there as it was.");
    }

    [Fact]
    public void IdentityProblem_ADroppedStepIsChanged_SaysItStaysAsItWas()
    {
        var run = Usual().Succeeded(0, "Copied.");
        var before = run with { DroppedSteps = [run.Steps[2] with { Id = 7 }], NextStepId = 8 };
        var after = before with { DroppedSteps = [before.DroppedSteps[0] with { Name = "Renamed" }] };

        SqliteRunStore.IdentityProblem(before, after)
            .ShouldBe("A step that leaves the list joins the run's dropped steps as it was, and a step dropped earlier stays there as it was.");
    }

    [Fact]
    public void IdentityProblem_ADroppedStepIsLost_SaysItStaysAsItWas()
    {
        var run = Usual().Succeeded(0, "Copied.");
        var before = run with { DroppedSteps = [run.Steps[2] with { Id = 7 }], NextStepId = 8 };
        var after = before with { DroppedSteps = [] };

        SqliteRunStore.IdentityProblem(before, after)
            .ShouldBe("A step that leaves the list joins the run's dropped steps as it was, and a step dropped earlier stays there as it was.");
    }

    [Fact]
    public void SameStartedSteps_NoStartedStepChanges_IsTrue()
    {
        var before = Usual().Succeeded(0, "Copied.").Starting(1);
        var after = before.Waiting(5, DateTimeOffset.UtcNow);

        SqliteRunStore.SameStartedSteps(before, after).ShouldBeTrue();
    }

    [Fact]
    public void SameStartedSteps_AttemptChanges_IsFalse()
    {
        var before = Usual().Succeeded(0, "Copied.").Starting(1);
        var after = before.WithStep(1, step => step with { Attempt = step.Attempt + 1 });

        SqliteRunStore.SameStartedSteps(before, after).ShouldBeFalse();
    }

    [Fact]
    public void SameStartedSteps_StartCommitChanges_IsFalse()
    {
        var before = Usual().Succeeded(0, "Copied.").Starting(1);
        var after = before.WithStep(1, step => step with { StartCommit = "deadbee" });

        SqliteRunStore.SameStartedSteps(before, after).ShouldBeFalse();
    }

    [Fact]
    public void SameStartedSteps_StartedAtChanges_IsFalse()
    {
        var before = Usual().Succeeded(0, "Copied.");
        var after = before.WithStep(0, step => step with { StartedAt = DateTimeOffset.UtcNow });

        SqliteRunStore.SameStartedSteps(before, after).ShouldBeFalse();
    }

    [Fact]
    public void SameStartedSteps_FinishedAtChanges_IsFalse()
    {
        var before = Usual().Succeeded(0, "Copied.");
        var after = before.WithStep(0, step => step with { FinishedAt = step.FinishedAt!.Value.AddMinutes(1) });

        SqliteRunStore.SameStartedSteps(before, after).ShouldBeFalse();
    }

    [Fact]
    public void SameStartedSteps_AWaitingStepChanges_IsTrue()
    {
        var before = Usual();
        var after = before.WithStep(1, step => step with
        {
            Attempt = 3,
            StartCommit = "deadbee",
            StartedAt = DateTimeOffset.UtcNow,
            FinishedAt = DateTimeOffset.UtcNow,
        });

        SqliteRunStore.SameStartedSteps(before, after).ShouldBeTrue();
    }

    private static Run Usual() => RunBuilder.Usual().Build();

    private static RunStep LoopStep(string name, RunStepOrigin origin = RunStepOrigin.ReviewLoop) =>
        StepBuilder.Edit().Named(name).InStage(RunStage.Plan).InsertedBy(origin, 1).Build();

    private static Run Dropping(Run run, int position, int count) => run with
    {
        Steps = [.. run.Steps.Take(position), .. run.Steps.Skip(position + count)],
        DroppedSteps = [.. run.DroppedSteps, .. run.Steps.Skip(position).Take(count)],
    };
}
