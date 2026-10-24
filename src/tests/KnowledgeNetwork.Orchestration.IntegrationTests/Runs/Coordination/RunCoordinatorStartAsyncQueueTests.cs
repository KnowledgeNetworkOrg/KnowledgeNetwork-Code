using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncQueueTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_RoomToStart_StartsAtOnce()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithRunOptions(Limit(5))
                .Build();

            var started = await coordinator.StartAsync(Request());

            // The store makes Prepare's move in the same write that saves the run, so a run with room
            // is never seen waiting to start.
            Tuples(store.Moves(started.Id))[0].ShouldBe((0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running));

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Limit(1))
                .WithReporter(reporter)
                .Build();

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            second.State.ShouldBe(RunState.Queued);
            store.Find(second.Id)!.State.ShouldBe(RunState.Queued);
            store.Moves(second.Id).ShouldBeEmpty();
            steps.RanFor.ShouldNotContain(second.Id);

            // Started was told once, for the first run.
            reporter.Told.ShouldBe(new[] { RunMoment.Started });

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Limit(1))
                .Build();

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            steps.Release();

            var finished = await WaitForEnd(store, second.Id);

            finished.State.ShouldBe(RunState.Finished);

            // Started by the ordinary move, as any run's Prepare is.
            Tuples(store.Moves(second.Id))[0].ShouldBe((0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running));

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Limit(1))
                .Build();

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());
            var third = await coordinator.StartAsync(Request());

            steps.Release();

            await WaitForEnd(store, third.Id);

            steps.RanFor.Distinct().ToArray().ShouldBe([first.Id, second.Id, third.Id]);

            await EndedAndDiscarded(coordinator, store, first.Id, second.Id, third.Id);
        });
    }

    [Fact]
    public async Task StartAsync_RunWaitsAtAPersonsStep_KeepsItsPlace()
    {
        // A run waiting for a person still holds its place, so a second run must wait for it (#200).
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithRunOptions(Limit(1))
                .WithWorkflows(ApproveList())
                .Build();

            var first = await coordinator.StartAsync(Request());
            await WaitForApprove(store, first.Id);

            var second = await coordinator.StartAsync(Request());

            // The first run still holds the one place, so the second waits and never starts.
            second.State.ShouldBe(RunState.Queued);
            store.Find(second.Id)!.State.ShouldBe(RunState.Queued);
            coordinator.Queue().Waiting.ToArray().ShouldBe([second.Id]);
            store.Moves(second.Id).ShouldBeEmpty();

            // Answering the first walks it to its end, which gives up its place and starts the second.
            (await coordinator.AnswerAsync(first.Id, "Looks good."))!.Succeeded.ShouldBeTrue();
            await WaitForApprove(store, second.Id);

            store.Find(first.Id)!.State.ShouldBe(RunState.Finished);

            await Cleared(coordinator, second.Id);
            await Cleared(coordinator, first.Id);
        });
    }

    [Fact]
    public async Task StartAsync_RunWaitingForAPersonIsCancelled_StartsTheQueuedRun()
    {
        // Cancelling a run waiting for a person ends it and gives up its place, so the queued run
        // starts (#505).
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithRunOptions(Limit(1))
                .WithWorkflows(ApproveList())
                .Build();

            var first = await coordinator.StartAsync(Request());
            await WaitForApprove(store, first.Id);

            var second = await coordinator.StartAsync(Request());

            second.State.ShouldBe(RunState.Queued);

            (await coordinator.CancelAsync(first.Id))!.Succeeded.ShouldBeTrue();

            store.Find(first.Id)!.State.ShouldBe(RunState.Cancelled);
            await WaitForApprove(store, second.Id);

            await Cleared(coordinator, second.Id);
            await Cleared(coordinator, first.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepRunsOutOfAllowance_HoldsTheQueue()
    {
        // Starting another run now would spend the same allowance, so none starts, even with a free slot.
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan", RanOutOfAllowance());

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Limit(1))
                .Build();

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            steps.Release();

            await WaitUntil(store, first.Id, run => run.State == RunState.Interrupted);
            await WaitUntilNoPassUnderWay(coordinator);

            var queue = coordinator.Queue();

            queue.Held.ShouldBeTrue();
            queue.Waiting.ToArray().ShouldBe([second.Id]);
            store.Find(second.Id)!.State.ShouldBe(RunState.Queued);
            store.Moves(second.Id).ShouldBeEmpty();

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Limit(1))
                .Build();

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            steps.Release();

            var finished = await WaitForEnd(store, second.Id);

            store.Find(first.Id)!.State.ShouldBe(RunState.Failed);
            finished.State.ShouldBe(RunState.Finished);
            coordinator.Queue().Held.ShouldBeFalse();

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Limit(5))
                .Build();

            var started = await coordinator.StartAsync(Request());

            started.State.ShouldBe(RunState.Queued);
            store.Moves(started.Id).ShouldBeEmpty();
            steps.Ran.ShouldBeEmpty();
            coordinator.Queue().Held.ShouldBeTrue();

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(options)
                .Build();

            var first = await coordinator.StartAsync(Request());
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());

            store.Find(second.Id)!.State.ShouldBe(RunState.Queued);

            // The settings file being rewritten, which the coordinator hears without being asked.
            options.Set(new RunOptions { RunsAtOnce = 2 });

            await WaitUntil(store, second.Id, run => run.State != RunState.Queued);

            // The first run is still held, so the second started beside it rather than after it.
            store.Find(first.Id)!.State.ShouldBe(RunState.Working);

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Limit(2))
                .Build();

            var started = await Task.WhenAll(
                Enumerable.Range(0, 40).Select(_ => Task.Run(() => coordinator.StartAsync(Request()))));

            foreach (var run in started)
            {
                var ended = await WaitForEnd(store, run.Id);

                ended.State.ShouldBe(RunState.Finished);
            }

            steps.MostAtOnce.ShouldBeInRange(1, 2);
            coordinator.Queue().Waiting.ShouldBeEmpty();

            await EndedAndDiscarded(coordinator, store, [.. started.Select(run => run.Id)]);
        });
    }

    [Fact]
    public async Task StartAsync_ManyAtOnceWithStepsHeld_StartsTheLimitAndQueuesTheRest()
    {
        await WithFreshStore(async store =>
        {
            var steps = new GatedSteps("Plan");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Limit(3))
                .Build();

            var started = await Task.WhenAll(
                Enumerable.Range(0, 12).Select(_ => Task.Run(() => coordinator.StartAsync(Request()))));

            await steps.Arrived(3);

            var queue = coordinator.Queue();
            var states = started.Select(run => store.Find(run.Id)!.State).ToList();

            queue.Working.ShouldBe(3);
            queue.Waiting.Count.ShouldBe(9);
            states.Count(state => state == RunState.Working).ShouldBe(3);
            states.Count(state => state == RunState.Queued).ShouldBe(9);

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
            var stranded = store.Add(RunBuilder.Usual().Build(), start: false);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithRunOptions(Limit(5))
                .Build();

            var pressed = await coordinator.StartAsync(Request());

            (await WaitForEnd(store, stranded.Id)).State.ShouldBe(RunState.Finished);
            (await WaitForEnd(store, pressed.Id)).State.ShouldBe(RunState.Finished);

            await EndedAndDiscarded(coordinator, store, stranded.Id, pressed.Id);
        });
    }
}
