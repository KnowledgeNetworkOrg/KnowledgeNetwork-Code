using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

public sealed partial class RunCoordinatorTests
{
    [Fact]
    public async Task Queue_RunPausedAtADecision_HoldsNoSlot()
    {
        // A paused run rests, so under the run limit it must not keep another run waiting (#200).
        await WithFreshStore(async store =>
        {
            using var coordinator = Limited(store, FlaggingOnce(), Limit(1));

            var first = await PausedAtADecide(coordinator, store);

            await WaitUntilNoneWorking(coordinator);

            var queue = coordinator.Queue();

            Assert.Equal(0, queue.Working);
            Assert.Empty(queue.Waiting);

            // With the one slot free, a second run starts at once and walks to its end.
            var second = await coordinator.StartAsync(Request());
            var finished = await WaitUntil(store, second.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(RunState.Paused, store.Find(first.Id)!.State);

            await Cleared(coordinator, first.Id);
            await Discarded(coordinator, second.Id);
        });
    }

    [Fact]
    public async Task ReleaseQueue_HeldQueue_StartsTheQueuedRun()
    {
        await WithFreshStore(async store =>
        {
            var holder = HoldingRun(store);

            using var coordinator = Limited(store, new PretendSteps(PretendSteps.Fine), Limit(5));

            var queued = await coordinator.StartAsync(Request());

            Assert.True(coordinator.ReleaseQueue());

            var finished = await WaitUntil(
                store, queued.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);

            // The mark sits on the step that held the queue, so the same run running out again after
            // a retry holds it again.
            Assert.NotNull(store.Find(holder.Id)!.Steps[1].QueueReleasedAt);
            Assert.False(coordinator.Queue().Held);

            await EndedAndDiscarded(coordinator, store, holder.Id, queued.Id);
        });
    }

    [Fact]
    public Task ReleaseQueue_NothingHeld_ReturnsFalse() =>
        WithFreshStore(store =>
        {
            using var coordinator = NewCoordinator(store);

            Assert.False(coordinator.ReleaseQueue());

            // A run the tool stopping interrupted holds nothing: only the allowance event does.
            StoredRuns.AddWithMoves(
                store,
                NewStoredRun()
                    .Succeeded(0, "Copied the repository and cut a branch.")
                    .Interrupted(1, "The tool was stopped before this step finished."));

            Assert.False(coordinator.ReleaseQueue());

            return Task.CompletedTask;
        });

    [Fact]
    public async Task Queue_TwoQueued_ListsThemInOrder()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");

            using var coordinator = Limited(store, steps, Limit(1));

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());
            var third = await coordinator.StartAsync(Request());

            var queue = coordinator.Queue();

            Assert.Equal(1, queue.RunsAtOnce);
            Assert.Equal(1, queue.Working);
            Assert.False(queue.Held);
            Assert.Equal([second.Id, third.Id], queue.Waiting.ToArray());

            steps.Release();
            await EndedAndDiscarded(coordinator, store, first.Id, second.Id, third.Id);
        });
    }

    [Fact]
    public async Task ReleaseQueue_SameRunRunsOutAgainAfterARetry_HoldsTheQueueAgain()
    {
        // The release is marked on the step, and only a release later than the allowance move ends
        // the hold: a second running out, after the retry, is a new move and holds it again.
        await WithFreshStore(store =>
        {
            var holder = HoldingRun(store);

            using var coordinator = NewCoordinator(store);

            Assert.True(coordinator.Queue().Held);
            Assert.True(coordinator.ReleaseQueue());
            Assert.False(coordinator.Queue().Held);

            Assert.IsType<MoveResult.Moved>(store.Move(holder.Id, 1, StepEvent.Retry));
            Assert.IsType<MoveResult.Moved>(
                store.Move(holder.Id, 1, StepEvent.RunOutOfAllowance, "The account's allowance ran out."));

            Assert.True(coordinator.Queue().Held);

            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task ReleaseQueue_AnotherRunRunsOutAfterIt_HoldsTheQueueAgain()
    {
        await WithFreshStore(async store =>
        {
            var holder = HoldingRun(store);
            var steps = new HeldSteps("Plan", RanOutOfAllowance());

            using var coordinator = Limited(store, steps, Limit(5));

            Assert.True(coordinator.ReleaseQueue());

            var second = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            steps.Release();
            await WaitUntil(store, second.Id, run => run.State == RunState.Interrupted);

            Assert.True(coordinator.Queue().Held);

            var third = await coordinator.StartAsync(Request());

            Assert.Equal(RunState.Queued, third.State);

            await Cleared(coordinator, third.Id);
            await Cleared(coordinator, second.Id);
            await Cleared(coordinator, holder.Id);
        });
    }

    [Fact]
    public Task Queue_LookedAtAgain_ReadsAnInterruptedRunsMovesOnce() =>
        WithFreshStore(store =>
        {
            // The run board asks every few seconds; an interrupted run's ending cannot change until it
            // is retried, so reading its whole history on every ask is work thrown away.
            var holder = HoldingRun(store);
            var counting = new CountingStore(store);

            using var coordinator = Coordinated(
                counting, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            for (var ask = 0; ask < 5; ask++)
            {
                Assert.True(coordinator.Queue().Held);
            }

            Assert.Equal(1, counting.MovesReadFor(holder.Id));

            return Task.CompletedTask;
        });
}
