using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed partial class RunCoordinatorTests
{
    [Fact]
    public async Task StartAsync_AgentSilentPastTheNote_SaysSoOnTheStep()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var clock = new FakeTimeProvider();
            var steps = new SilentSteps(events);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithEvents(events)
                .WithRunOptions(Silence(note: 1, stop: 5))
                .WithPower(power)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(1));

            var said = await WaitUntil(
                store,
                started.Id,
                run => Step(run, "Plan").Detail == "No word from the agent for 1 minute.",
                clock);

            Step(said, "Plan").State.ShouldBe(RunStepState.Running);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AgentSpeaksAfterTheNote_ClearsIt()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var clock = new FakeTimeProvider();
            var steps = new SilentSteps(events);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithEvents(events)
                .WithRunOptions(Silence(note: 1, stop: 5))
                .WithPower(power)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(1));

            await WaitUntil(store, started.Id, run => Step(run, "Plan").Detail is not null, clock);

            steps.Speak(started.Id, 1);

            var cleared = await WaitUntil(store, started.Id, run => Step(run, "Plan").Detail is null, clock);

            Step(cleared, "Plan").State.ShouldBe(RunStepState.Running);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AgentSilentPastTheStop_InterruptsTheStep()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var clock = new FakeTimeProvider();
            var pullRequests = new PretendPullRequests();
            var steps = new SilentSteps(events, silent: "Edit");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Review,
                    RunStepKind.Edit,
                    RunStepKind.Land)))
                .WithReporter(reporter)
                .WithEvents(events)
                .WithPullRequests(pullRequests)
                .WithRunOptions(Silence(note: 1, stop: 2))
                .WithPower(power)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(2));

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id), clock);

            stopped.State.ShouldBe(RunState.Interrupted);
            Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == 3).ShouldBe([
                    (3, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (3, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted),
                ]);

            Step(stopped, "Edit").Detail.ShouldStartWith("No word from the agent for 2 minutes, so this step was stopped.", Case.Sensitive);
            reporter.Told.ShouldBe(new[] { RunMoment.Started });
            pullRequests.Asked.ShouldNotBeNull();
            pullRequests.Closed.ShouldBeNull();

            await Discarded(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepThrowsAfterASilence_KeepsItsFailureSentence()
    {
        // Ending a failed step tells GitHub, which takes seconds; a watch still polling then would
        // write its note over the failure.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var clock = new FakeTimeProvider();
            var steps = new SilentSteps(events);
            var telling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reporter = new PretendReporter
            {
                WhenTold = async moment =>
                {
                    if (moment == RunMoment.Failed)
                    {
                        telling.TrySetResult();
                        await told.Task;
                    }
                },
            };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithReporter(reporter)
                .WithEvents(events)
                .WithRunOptions(Silence(note: 1, stop: 5))
                .WithPower(power)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            steps.Break();
            await telling.Task.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(1));
            clock.Advance(WellPastALook);

            // A poll that should have ended would write its note on its own thread after the move returns.
            await Task.Delay(200);
            told.SetResult();

            var failed = await WaitUntil(store, started.Id, run => run.State == RunState.Failed);

            Step(failed, "Plan").Detail.ShouldBe("The plan step could not be run: boom");

            await Discarded(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_SilenceWatchOff_NeverStops()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var clock = new FakeTimeProvider();
            var steps = new SilentSteps(events);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithEvents(events)
                .WithRunOptions(Silence(note: 0, stop: 0))
                .WithPower(power)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(100));
            clock.Advance(WellPastALook);

            // A wrong stop would land on the watch's own thread after the move returns.
            await Task.Delay(200);

            store.Find(started.Id)!.State.ShouldBe(RunState.Working);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_SilentStepStopped_StartsTheQueuedRun()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var clock = new FakeTimeProvider();
            var steps = new SilentSteps(events);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithEvents(events)
                .WithRunOptions(Silence(note: 1, stop: 2, runsAtOnce: 1))
                .WithPower(power)
                .WithTime(clock)
                .Build();

            var first = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());
            store.Find(second.Id)!.State.ShouldBe(RunState.Queued);

            power.Pass(TimeSpan.FromMinutes(2));

            await WaitUntil(store, first.Id, run => run.State == RunState.Interrupted, clock);

            var started = await WaitUntil(store, second.Id, run => run.State == RunState.Working);

            (started.State == RunState.Working).ShouldBeTrue();
            coordinator.Queue().Held.ShouldBeFalse();

            await Discarded(coordinator, first.Id);
            await Cleared(coordinator, second.Id);
        });
    }
}
