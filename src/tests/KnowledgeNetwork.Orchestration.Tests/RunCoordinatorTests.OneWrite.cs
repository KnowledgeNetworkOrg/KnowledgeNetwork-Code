using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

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

            using var coordinator = Coordinated(
                changes, Checking(CheckVerdict.Fail), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.Contains(StepEvent.RequestFix, changes.MovesThatChangedTheList);
            Assert.Equal(0, changes.UpdatesThatChangedTheList);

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

            using var coordinator = Coordinated(
                changes, Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass), new PretendPersonSteps(),
                new PretendLanding(), new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Contains(StepEvent.Finish, changes.MovesThatChangedTheList);
            Assert.Equal(0, changes.UpdatesThatChangedTheList);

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

            using var coordinator = Coordinated(
                changes, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), baseMerge: baseMerge);

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Contains(StepEvent.Finish, changes.MovesThatChangedTheList);
            Assert.Contains(
                finished.Steps,
                step => step.Kind == RunStepKind.Check && step.Origin == RunStepOrigin.LandLoop);

            // The one update is the trial merge's own write of the Resolve: no step ended there, so
            // there is no ending for it to go with.
            Assert.Equal(1, changes.UpdatesThatChangedTheList);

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

            using var coordinator = Coordinated(
                changes, Checking(CheckVerdict.Fail), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());
            var failed = await WaitUntil(store, started.Id, run => run.State is RunState.Failed);

            var checkAt = failed.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Check);

            Assert.Equal(RunStepState.Failed, failed.Steps[checkAt].State);
            Assert.Equal(CheckVerdict.Fail, failed.Steps[checkAt].CheckVerdict);
            Assert.DoesNotContain(failed.Steps, step => step.Name == "Fix");
            Assert.DoesNotContain(store.Moves(started.Id), move => move.Event == StepEvent.RequestFix);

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

            using var coordinator = Coordinated(
                new ListRefusingStore(store), new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(),
                landing, new PretendWorkspaces(), new DefaultWorkflowSource(),
                baseMerge: new PretendBaseMerge(["README.md"]));

            var started = await coordinator.StartAsync(Request());
            var failed = await WaitUntil(store, started.Id, run => run.State is RunState.Failed);

            Assert.Equal(RunStepState.Failed, failed.Steps[^1].State);
            Assert.Contains("could not be written", failed.Steps[^1].Detail);
            Assert.DoesNotContain(failed.Steps, step => step.Name == "Resolve");
            Assert.False(landing.WasAsked);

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

            using var coordinator = Coordinated(
                changes, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            await WaitUntil(store, started.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Contains(StepEvent.ContinueWithFeedback, changes.MovesThatChangedTheList);
            Assert.Equal(0, changes.UpdatesThatChangedTheList);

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

            using var coordinator = Coordinated(
                changes, Checking(CheckVerdict.Fail), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) >= 2);

            Assert.Contains(StepEvent.ContinueWithFeedback, changes.MovesThatChangedTheList);
            Assert.Equal(0, changes.UpdatesThatChangedTheList);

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

            using var coordinator = Coordinated(
                changes, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), baseMerge: baseMerge);

            var started = await coordinator.StartAsync(Request());

            var atDecide = await WaitUntil(
                store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            var decideAt = atDecide.Steps.ToList().FindIndex(step => step.Name == "Decide");

            Assert.True((await coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback))!.Succeeded);

            var continued = await WaitUntil(
                store, started.Id, run => run.Steps.Count(step => step.Name == "Decide" && step.StartedAt is not null) == 2);

            Assert.Contains(StepEvent.ContinueWithFeedback, changes.MovesThatChangedTheList);
            Assert.Equal("Resolve", continued.Steps[decideAt + 1].Name);

            // Each update is a trial merge's own write of its Decide; the answer wrote none.
            Assert.Equal(baseMerge.Trials, changes.UpdatesThatChangedTheList);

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

            using var coordinator = Coordinated(
                changes, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            var waiting = await WaitUntil(
                store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            var answer = await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback);

            Assert.NotNull(answer);
            Assert.False(answer.Succeeded);
            Assert.Contains("still waiting", answer.Detail);

            var after = store.Find(started.Id)!;

            Assert.Equal(RunStepState.Waiting, after.Steps[decideAt].State);
            Assert.DoesNotContain(store.Moves(started.Id), move => move.Event == StepEvent.ContinueWithFeedback);

            await Cleared(coordinator, started.Id);
        });
    }
}
