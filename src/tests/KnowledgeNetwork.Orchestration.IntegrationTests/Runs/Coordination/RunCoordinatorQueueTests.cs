using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepMoves;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorQueueTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task Queue_RunPausedAtADecision_KeepsItsPlace()
    {
        // A paused run rests, but under the run limit it keeps its place until it ends (#200).
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithRunOptions(Limit(1))
                .Build();

            var first = await PausedAtADecide(coordinator, store);

            await WaitUntilNoPassUnderWay(coordinator);

            var queue = coordinator.Queue();

            queue.Working.ShouldBe(1);
            queue.Waiting.ShouldBeEmpty();

            // The one place is held, so a second run waits in the queue rather than starting.
            var second = await coordinator.StartAsync(Request());

            second.State.ShouldBe(RunState.Queued);
            store.Find(second.Id)!.State.ShouldBe(RunState.Queued);
            store.Find(first.Id)!.State.ShouldBe(RunState.Paused);

            // Clearing the first gives up its place, and the second starts: clearing both, the first
            // first, stops a plain Discard on the second being refused for a moment.
            await Cleared(coordinator, first.Id);
            await Cleared(coordinator, second.Id);
        });
    }

    [Fact]
    public async Task ReleaseQueue_HeldQueue_StartsTheQueuedRun()
    {
        await WithFreshStore(async store =>
        {
            var holder = HoldingRun(store);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithRunOptions(Limit(5))
                .Build();

            var queued = await coordinator.StartAsync(Request());

            coordinator.ReleaseQueue().ShouldBeTrue();

            var finished = await WaitForEnd(store, queued.Id);

            finished.State.ShouldBe(RunState.Finished);

            // The mark sits on the step that held the queue, so the same run running out again after
            // a retry holds it again.
            store.Find(holder.Id)!.Steps[1].QueueReleasedAt.ShouldNotBeNull();
            coordinator.Queue().Held.ShouldBeFalse();

            await EndedAndDiscarded(coordinator, store, holder.Id, queued.Id);
        });
    }

    [Fact]
    public async Task StartAsync_Always_StampsTheRunFromTheCoordinatorsClock()
    {
        await WithFreshStore(async store =>
        {
            var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());

            store.Find(started.Id)!.StartedAt.ShouldBe(clock.GetUtcNow());

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task ReleaseQueue_Always_StampsTheReleaseFromTheCoordinatorsClock()
    {
        // The queue compares the release with the move that held it, so the store and the coordinator
        // must be reading the same clock.
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var folder = new TempFolder("kn-coordinator-");

        try
        {
            var store = new WatchedRunStore(new SqliteRunStore(
                Path.Combine(folder.Path, "runs.db"), NullLogger<SqliteRunStore>.Instance, clock));

            var holder = HoldingRun(store);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithTime(clock)
                .Build();

            coordinator.ReleaseQueue().ShouldBeTrue();

            store.Find(holder.Id)!.Steps[1].QueueReleasedAt.ShouldBe(clock.GetUtcNow());

            await Rested(coordinator.AllWorkUnderWay());
        }
        finally
        {
            SqliteFiles.LetGoOfDatabasesIn(folder.Path);

            folder.Dispose();
        }
    }

    [Fact]
    public Task ReleaseQueue_NothingHeld_ReturnsFalse() =>
        WithFreshStore(store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            coordinator.ReleaseQueue().ShouldBeFalse();

            // A run the tool stopping interrupted holds nothing: only the allowance event does.
            StoredRuns.AddWithMoves(
                store,
                RunBuilder.Usual().Build()
                    .Succeeded(0, "Copied the repository and cut a branch.")
                    .Interrupted(1, "The tool was stopped before this step finished."));

            coordinator.ReleaseQueue().ShouldBeFalse();

            return Task.CompletedTask;
        });

    [Fact]
    public async Task Queue_TwoQueued_ListsThemInOrder()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Limit(1))
                .Build();

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TestWaits.StuckAfter);

            var second = await coordinator.StartAsync(Request());
            var third = await coordinator.StartAsync(Request());

            var queue = coordinator.Queue();

            queue.RunsAtOnce.ShouldBe(1);
            queue.Working.ShouldBe(1);
            queue.Held.ShouldBeFalse();
            queue.Waiting.ToArray().ShouldBe([second.Id, third.Id]);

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            coordinator.Queue().Held.ShouldBeTrue();
            coordinator.ReleaseQueue().ShouldBeTrue();
            coordinator.Queue().Held.ShouldBeFalse();

            store.Move(holder.Id, 1, StepEvent.Retry).ShouldBeOfType<MoveResult.Moved>();
            store.Move(holder.Id, 1, StepEvent.RunOutOfAllowance, "The account's allowance ran out.").ShouldBeOfType<MoveResult.Moved>();

            coordinator.Queue().Held.ShouldBeTrue();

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Limit(5))
                .Build();

            coordinator.ReleaseQueue().ShouldBeTrue();

            var second = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TestWaits.StuckAfter);

            steps.Release();
            await WaitUntil(store, second.Id, run => run.State == RunState.Interrupted);

            coordinator.Queue().Held.ShouldBeTrue();

            var third = await coordinator.StartAsync(Request());

            third.State.ShouldBe(RunState.Queued);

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

            using var coordinator = new RunCoordinatorBuilder(counting)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .Build();

            for (var ask = 0; ask < 5; ask++)
            {
                coordinator.Queue().Held.ShouldBeTrue();
            }

            counting.MovesReadFor(holder.Id).ShouldBe(1);

            return Task.CompletedTask;
        });
}
