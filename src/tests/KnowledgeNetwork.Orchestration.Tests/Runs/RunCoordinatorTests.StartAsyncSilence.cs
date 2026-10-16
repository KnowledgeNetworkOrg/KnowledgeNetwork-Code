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

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

public sealed partial class RunCoordinatorTests
{
    [Fact]
    public async Task StartAsync_AgentSilentPastTheNote_SaysSoOnTheStep()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var steps = new SilentSteps(events);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), events: events, power: power,
                runOptions: Silence(note: 1, stop: 5), time: new HurriedTime());

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(1));

            var said = await WaitUntil(
                store, started.Id, run => Step(run, "Plan").Detail == "No word from the agent for 1 minute.");

            Assert.Equal(RunStepState.Running, Step(said, "Plan").State);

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
            var steps = new SilentSteps(events);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), events: events, power: power,
                runOptions: Silence(note: 1, stop: 5), time: new HurriedTime());

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(1));

            await WaitUntil(store, started.Id, run => Step(run, "Plan").Detail is not null);

            steps.Speak(started.Id, 1);

            var cleared = await WaitUntil(store, started.Id, run => Step(run, "Plan").Detail is null);

            Assert.Equal(RunStepState.Running, Step(cleared, "Plan").State);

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
            var pullRequests = new PretendPullRequests();
            var steps = new SilentSteps(events, silent: "Edit");

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Review,
                    RunStepKind.Edit,
                    RunStepKind.Land)),
                reporter, events, pullRequests: pullRequests, power: power,
                runOptions: Silence(note: 1, stop: 2), time: new HurriedTime());

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(2));

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Interrupted, stopped.State);
            Assert.Equal(
                [
                    (3, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (3, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted),
                ],
                Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == 3));

            Assert.StartsWith(
                "No word from the agent for 2 minutes, so this step was stopped.",
                Step(stopped, "Edit").Detail);
            Assert.Equal(new[] { RunMoment.Started }, reporter.Told);
            Assert.NotNull(pullRequests.Asked);
            Assert.Null(pullRequests.Closed);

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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), reporter, events, power: power,
                runOptions: Silence(note: 1, stop: 5), time: new HurriedTime());

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            steps.Break();
            await telling.Task.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(1));
            await Task.Delay(200);
            told.SetResult();

            var failed = await WaitUntil(store, started.Id, run => run.State == RunState.Failed);

            Assert.Equal("The plan step could not be run: boom", Step(failed, "Plan").Detail);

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
            var steps = new SilentSteps(events);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), events: events, power: power,
                runOptions: Silence(note: 0, stop: 0), time: new HurriedTime());

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(100));

            await Task.Delay(200);

            Assert.Equal(RunState.Working, store.Find(started.Id)!.State);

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
            var steps = new SilentSteps(events);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), events: events, power: power,
                runOptions: Silence(note: 1, stop: 2, runsAtOnce: 1), time: new HurriedTime());

            var first = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            var second = await coordinator.StartAsync(Request());
            Assert.Equal(RunState.Queued, store.Find(second.Id)!.State);

            power.Pass(TimeSpan.FromMinutes(2));

            await WaitUntil(store, first.Id, run => run.State == RunState.Interrupted);

            var started = await WaitUntil(store, second.Id, run => run.State == RunState.Working);

            Assert.True(started.State == RunState.Working);
            Assert.False(coordinator.Queue().Held);

            await Discarded(coordinator, first.Id);
            await Cleared(coordinator, second.Id);
        });
    }
}
