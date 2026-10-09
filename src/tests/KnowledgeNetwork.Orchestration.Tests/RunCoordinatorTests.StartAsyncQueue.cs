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
    public async Task StartAsync_RoomToStart_StartsAtOnce()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = Limited(store, new PretendSteps(PretendSteps.Fine), Limit(5));

            var started = await coordinator.StartAsync(Request());

            // The store makes Prepare's move in the same write that saves the run, so a run with room
            // is never seen waiting to start.
            Assert.Equal(
                (0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                Tuples(store.Moves(started.Id))[0]);

            await EndedAndDiscarded(coordinator, store, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LimitReached_RecordsTheRunAsQueued()
    {
        // The second run is saved and shown, but nothing of it starts: no move, no step run, and the
        // board is not told that a card was taken.
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");
            var reporter = new PretendReporter();

            using var coordinator = Limited(store, steps, Limit(1), reporter: reporter);

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            Assert.Equal(RunState.Queued, second.State);
            Assert.Equal(RunState.Queued, store.Find(second.Id)!.State);
            Assert.Empty(store.Moves(second.Id));
            Assert.DoesNotContain(second.Id, steps.RanFor);

            // Started was told once, for the first run.
            Assert.Equal(new[] { RunMoment.Started }, reporter.Told);

            steps.Release();
            await EndedAndDiscarded(coordinator, store, first.Id, second.Id);
        });
    }

    [Fact]
    public async Task StartAsync_FirstRunEnds_StartsTheQueuedRun()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");

            using var coordinator = Limited(store, steps, Limit(1));

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            steps.Release();

            var finished = await WaitUntil(
                store, second.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Finished, finished.State);

            // Started by the ordinary move, as any run's Prepare is.
            Assert.Equal(
                (0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                Tuples(store.Moves(second.Id))[0]);

            await EndedAndDiscarded(coordinator, store, first.Id, second.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TwoRunsQueued_StartsTheLongestWaitingFirst()
    {
        // Only one run can start when the first ends, and it must be the one asked for first.
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");

            using var coordinator = Limited(store, steps, Limit(1));

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());
            var third = await coordinator.StartAsync(Request());

            steps.Release();

            await WaitUntil(store, third.Id, run => run.State.IsEnded());

            Assert.Equal([first.Id, second.Id, third.Id], steps.RanFor.Distinct().ToArray());

            await EndedAndDiscarded(coordinator, store, first.Id, second.Id, third.Id);
        });
    }

    [Fact]
    public async Task StartAsync_RunWaitsAtAPersonsStep_FreesItsSlot()
    {
        // A run waiting for a person is not working, so it must not keep another run from starting.
        await WithFreshStore(async store =>
        {
            using var coordinator = Limited(
                store, new PretendSteps(PretendSteps.Fine), Limit(1), workflows: ApproveList());

            var first = await coordinator.StartAsync(Request());
            await WaitUntil(store, first.Id, run => Step(run, "Approve").StartedAt is not null);

            var second = await coordinator.StartAsync(Request());

            // With the first run's slot still taken, the second would wait in the queue for ever.
            var waiting = await WaitUntil(store, second.Id, run => Step(run, "Approve").StartedAt is not null);

            Assert.Equal(RunState.Idle, waiting.State);
            Assert.Equal(RunState.Idle, store.Find(first.Id)!.State);

            await Cleared(coordinator, first.Id);
            await Cleared(coordinator, second.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepRunsOutOfAllowance_HoldsTheQueue()
    {
        // Starting another run now would spend the same allowance, so none starts, even with a free slot.
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan", RanOutOfAllowance());

            using var coordinator = Limited(store, steps, Limit(1));

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            steps.Release();

            await WaitUntil(store, first.Id, run => run.State == RunState.Interrupted);
            await WaitUntilNoneWorking(coordinator);

            var queue = coordinator.Queue();

            Assert.True(queue.Held);
            Assert.Equal([second.Id], queue.Waiting.ToArray());
            Assert.Equal(RunState.Queued, store.Find(second.Id)!.State);
            Assert.Empty(store.Moves(second.Id));

            await Cleared(coordinator, second.Id);
            await Cleared(coordinator, first.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepFails_StartsTheQueuedRun()
    {
        // A failure frees the slot and holds nothing: only an allowance ending holds the queue.
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps(
                "Plan",
                new AgentStepResult { Succeeded = false, Detail = "The plan step failed: the agent said nothing." });

            using var coordinator = Limited(store, steps, Limit(1));

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            steps.Release();

            var finished = await WaitUntil(
                store, second.Id, run => run.State is RunState.Finished or RunState.Failed);

            Assert.Equal(RunState.Failed, store.Find(first.Id)!.State);
            Assert.Equal(RunState.Finished, finished.State);
            Assert.False(coordinator.Queue().Held);

            await EndedAndDiscarded(coordinator, store, first.Id, second.Id);
        });
    }

    [Fact]
    public async Task StartAsync_QueueHeld_QueuesEvenWithRoom()
    {
        await WithFreshStore(async store =>
        {
            HoldingRun(store);

            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = Limited(store, steps, Limit(5));

            var started = await coordinator.StartAsync(Request());

            Assert.Equal(RunState.Queued, started.State);
            Assert.Empty(store.Moves(started.Id));
            Assert.Empty(steps.Ran);
            Assert.True(coordinator.Queue().Held);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LimitRaisedWhileRunsWait_StartsThem()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");
            var options = Limit(1);

            using var coordinator = Limited(store, steps, options);

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            Assert.Equal(RunState.Queued, store.Find(second.Id)!.State);

            // The settings file being rewritten, which the coordinator hears without being asked.
            options.Set(new RunOptions { RunsAtOnce = 2 });

            await WaitUntil(store, second.Id, run => run.State != RunState.Queued);

            // The first run is still held, so the second started beside it rather than after it.
            Assert.Equal(RunState.Working, store.Find(first.Id)!.State);

            steps.Release();
            await EndedAndDiscarded(coordinator, store, first.Id, second.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ManyAtOnceWithShortSteps_NeverGoesOverTheLimitAndStrandsNone()
    {
        // Forty presses of Run at the same moment, two slots: the one lock deciding start or wait is
        // all that keeps a third run from starting, and every run must still get its turn.
        await WithFreshStore(async store =>
        {
            var steps = new CountingSteps();

            using var coordinator = Limited(store, steps, Limit(2));

            var started = await Task.WhenAll(
                Enumerable.Range(0, 40).Select(_ => Task.Run(() => coordinator.StartAsync(Request()))));

            foreach (var run in started)
            {
                var ended = await WaitUntil(store, run.Id, current => current.State.IsEnded());

                Assert.Equal(RunState.Finished, ended.State);
            }

            Assert.InRange(steps.MostAtOnce, 1, 2);
            Assert.Empty(coordinator.Queue().Waiting);

            await EndedAndDiscarded(coordinator, store, [.. started.Select(run => run.Id)]);
        });
    }

    [Fact]
    public async Task StartAsync_ManyAtOnceWithStepsHeld_StartsTheLimitAndQueuesTheRest()
    {
        await WithFreshStore(async store =>
        {
            var steps = new GatedSteps("Plan");

            using var coordinator = Limited(store, steps, Limit(3));

            var started = await Task.WhenAll(
                Enumerable.Range(0, 12).Select(_ => Task.Run(() => coordinator.StartAsync(Request()))));

            await steps.Arrived(3);

            var queue = coordinator.Queue();
            var states = started.Select(run => store.Find(run.Id)!.State).ToList();

            Assert.Equal(3, queue.Working);
            Assert.Equal(9, queue.Waiting.Count);
            Assert.Equal(3, states.Count(state => state == RunState.Working));
            Assert.Equal(9, states.Count(state => state == RunState.Queued));

            steps.Release();
            await EndedAndDiscarded(coordinator, store, [.. started.Select(run => run.Id)]);
        });
    }

    [Fact]
    public async Task StartAsync_QueuedRunBesideFreeSlots_StartsBothRatherThanWaitingForARunToEnd()
    {
        // A run left waiting beside free slots, as one failed offer of the queue would leave it.
        // Nothing is working, so no run ending will offer the slots again: the next press must.
        await WithFreshStore(async store =>
        {
            var stranded = store.Add(NewStoredRun(), start: false);

            using var coordinator = Limited(store, new PretendSteps(PretendSteps.Fine), Limit(5));

            var pressed = await coordinator.StartAsync(Request());

            Assert.Equal(
                RunState.Finished,
                (await WaitUntil(store, stranded.Id, run => run.State.IsEnded())).State);
            Assert.Equal(
                RunState.Finished,
                (await WaitUntil(store, pressed.Id, run => run.State.IsEnded())).State);

            await EndedAndDiscarded(coordinator, store, stranded.Id, pressed.Id);
        });
    }
}
