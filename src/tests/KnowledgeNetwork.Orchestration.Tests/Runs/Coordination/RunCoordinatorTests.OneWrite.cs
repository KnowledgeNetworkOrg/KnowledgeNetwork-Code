using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.Coordination;

/// <summary>
/// One decision, one write: a step's ending, or a person's answer, and every step it adds or drops
/// are saved together, so a run stopped between two steps has the whole list the loop chose rather
/// than the ending without its steps (#194, #268).
/// </summary>
public sealed partial class RunCoordinatorTests
{
    [Fact]
    public async Task StartAsync_CheckEndingAndItsFix_AreOneWrite()
    {
        // A Check that said FAIL moves RequestFix in the same write that adds the Fix and Check it
        // asked for, so the ending can never be stored without them.
        await WithFreshStore(async store =>
        {
            var changes = new ListChangeStore(store);

            using var coordinator = new RunCoordinatorBuilder(changes)
                .WithAgentSteps(Checking(CheckVerdict.Fail))
                .WithWorkflows(NoReviewList())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForDecide(store, started.Id);

            changes.MovesThatChangedTheList.ShouldContain(StepEvent.RequestFix);
            changes.UpdatesThatChangedTheList.ShouldBe(0);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewEndingAndItsFix_AreOneWrite()
    {
        // A Review that said REVISE finishes in the same write that adds the Fix and fresh Review of
        // the next round.
        await WithFreshStore(async store =>
        {
            var changes = new ListChangeStore(store);

            using var coordinator = new RunCoordinatorBuilder(changes)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass))
                .Build();

            var started = await coordinator.StartAsync(Request());

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            changes.MovesThatChangedTheList.ShouldContain(StepEvent.Finish);
            changes.UpdatesThatChangedTheList.ShouldBe(0);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ResolveEndingAndItsCheck_AreOneWrite()
    {
        // A Resolve that succeeded finishes in the same write that adds the Check that judges it.
        await WithFreshStore(async store =>
        {
            var changes = new ListChangeStore(store);
            var baseMerge = new PretendBaseMerge(["README.md"], []);

            using var coordinator = new RunCoordinatorBuilder(changes)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithBaseMerge(baseMerge)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            changes.MovesThatChangedTheList.ShouldContain(StepEvent.Finish);
            finished.Steps.ShouldContain(step => step.Kind == RunStepKind.Check && step.Origin == RunStepOrigin.LandLoop);

            // The one update is the trial merge's own write of the Resolve: no step ended there, so
            // there is no ending for it to go with.
            changes.UpdatesThatChangedTheList.ShouldBe(1);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckEndingThatCannotBeApplied_FailsWithoutAHalfMove()
    {
        // A loop's change that no longer fits the list must not leave the Check FixRequested with no
        // Fix after it: the ending is not half-written, and the run stops and says so.
        await WithFreshStore(async store =>
        {
            var changes = new ThrowingChangesStore(store, StepEvent.RequestFix);

            using var coordinator = new RunCoordinatorBuilder(changes)
                .WithAgentSteps(Checking(CheckVerdict.Fail))
                .WithWorkflows(NoReviewList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var failed = await WaitUntil(store, started.Id, run => run.State is RunState.Failed);

            var checkAt = failed.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Check);

            failed.Steps[checkAt].State.ShouldBe(RunStepState.Failed);
            failed.Steps[checkAt].CheckVerdict.ShouldBe(CheckVerdict.Fail);
            failed.Steps.ShouldNotContain(step => step.Name == "Fix");
            store.Moves(started.Id).ShouldNotContain(move => move.Event == StepEvent.RequestFix);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TrialMergeChangeThatCannotBeApplied_FailsAtLand()
    {
        // The trial merge writes its Resolve on its own. A write the store refuses fails the run at
        // Land and publishes nothing, rather than leaving it sitting until the next start (#194).
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(new ListRefusingStore(store))
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithBaseMerge(new PretendBaseMerge(["README.md"]))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var failed = await WaitUntil(store, started.Id, run => run.State is RunState.Failed);

            failed.Steps[^1].State.ShouldBe(RunStepState.Failed);
            failed.Steps[^1].Detail.ShouldNotBeNull().ShouldContain("could not be written", Case.Sensitive);
            failed.Steps.ShouldNotContain(step => step.Name == "Resolve");
            landing.WasAsked.ShouldBeFalse();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ReviewAnswerAndItsSteps_AreOneWrite()
    {
        // Continue with feedback at a review decision records the answer in the same write that adds
        // the Fix and fresh Review of the next round.
        await WithFreshStore(async store =>
        {
            var changes = new ListChangeStore(store);

            using var coordinator = new RunCoordinatorBuilder(changes)
                .WithAgentSteps(FlaggingOnce())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            changes.MovesThatChangedTheList.ShouldContain(StepEvent.ContinueWithFeedback);
            changes.UpdatesThatChangedTheList.ShouldBe(0);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_CheckAnswerAndItsSteps_AreOneWrite()
    {
        // Continue with feedback at a check decision records the answer in the same write that adds
        // the Fix and Check it asked for.
        await WithFreshStore(async store =>
        {
            var changes = new ListChangeStore(store);

            using var coordinator = new RunCoordinatorBuilder(changes)
                .WithAgentSteps(Checking(CheckVerdict.Fail))
                .WithWorkflows(NoReviewList())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) >= 2);

            changes.MovesThatChangedTheList.ShouldContain(StepEvent.ContinueWithFeedback);
            changes.UpdatesThatChangedTheList.ShouldBe(0);

            await Cleared(coordinator, waiting.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_LandAnswerAndItsSteps_AreOneWrite()
    {
        // Continue with feedback at a Land decision records the answer in the same write that adds
        // the Resolve of the next round.
        await WithFreshStore(async store =>
        {
            var changes = new ListChangeStore(store);
            var baseMerge = new PretendBaseMerge(["README.md"]);

            using var coordinator = new RunCoordinatorBuilder(changes)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithBaseMerge(baseMerge)
                .Build();

            var started = await coordinator.StartAsync(Request());

            var atDecide = await WaitForDecide(store, started.Id);

            var decideAt = atDecide.Steps.ToList().FindIndex(step => step.Name == "Decide");

            (await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded.ShouldBeTrue();

            var continued = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) == 2);

            changes.MovesThatChangedTheList.ShouldContain(StepEvent.ContinueWithFeedback);
            continued.Steps[decideAt + 1].Name.ShouldBe("Resolve");

            // Each update is a trial merge's own write of its Decide; the answer wrote none.
            changes.UpdatesThatChangedTheList.ShouldBe(baseMerge.Trials);

            await Cleared(coordinator, continued.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AnswerThatCannotBeApplied_LeavesTheRunWaiting()
    {
        // A loop's change that no longer fits the list must not seal the answer without it: the store
        // rolls the write back, and the person can answer the decision again.
        await WithFreshStore(async store =>
        {
            var changes = new ThrowingChangesStore(store, StepEvent.ContinueWithFeedback);

            using var coordinator = new RunCoordinatorBuilder(changes)
                .WithAgentSteps(FlaggingOnce())
                .Build();

            var started = await coordinator.StartAsync(Request());

            var waiting = await WaitForDecide(store, started.Id);

            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            var answer = await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback);

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeFalse();
            answer.Detail.ShouldContain("still waiting", Case.Sensitive);

            var after = store.Find(started.Id)!;

            after.Steps[decideAt].State.ShouldBe(RunStepState.Waiting);
            store.Moves(started.Id).ShouldNotContain(move => move.Event == StepEvent.ContinueWithFeedback);

            await Cleared(coordinator, started.Id);
        });
    }
}
