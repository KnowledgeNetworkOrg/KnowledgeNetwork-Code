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
using Microsoft.Extensions.Time.Testing;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

public sealed partial class RunCoordinatorTests
{
    [Fact]
    public async Task StartAsync_MachineSleptDuringAStep_SaysSoInItsSentence()
    {
        // A step that ran while the machine slept must say so, or its long time reads as a slow
        // agent.
        var power = new PretendMachinePower();

        var steps = new PretendSteps(step =>
        {
            if (step == "Plan")
            {
                power.Sleep(TimeSpan.FromHours(6) + TimeSpan.FromMinutes(36));
            }

            return PretendSteps.Fine(step);
        });

        var run = await RunToCompletion(steps, power: power);

        Assert.Equal(
            "The Plan step went fine. The machine slept for 6h 36m during this step.",
            Step(run, "Plan").Detail);
        // Each step is measured from its own start, so the steps after the sleep say nothing.
        Assert.DoesNotContain("slept", Step(run, "Edit").Detail);
    }

    [Fact]
    public async Task StartAsync_SleptUnderAnHour_SaysMinutesOnly()
    {
        var power = new PretendMachinePower();

        var steps = new PretendSteps(step =>
        {
            if (step == "Plan")
            {
                power.Sleep(TimeSpan.FromMinutes(45) + TimeSpan.FromSeconds(50));
            }

            return PretendSteps.Fine(step);
        });

        var run = await RunToCompletion(steps, power: power);

        Assert.EndsWith(" The machine slept for 45m during this step.", Step(run, "Plan").Detail);
    }

    [Fact]
    public async Task StartAsync_SleptUnderAMinute_SaysNothingOfIt()
    {
        // A gap shorter than a person would notice is not worth a sentence.
        var power = new PretendMachinePower();

        var steps = new PretendSteps(step =>
        {
            if (step == "Plan")
            {
                power.Sleep(TimeSpan.FromSeconds(30));
            }

            return PretendSteps.Fine(step);
        });

        var run = await RunToCompletion(steps, power: power);

        Assert.DoesNotContain("slept", Step(run, "Plan").Detail);
    }

    [Fact]
    public async Task StartAsync_StepFailsAfterTheMachineSlept_SaysSoInItsSentence()
    {
        // A step that failed after a sleep still carries the clause, so a person recovering it can
        // tell a long sleep from a slow agent.
        var power = new PretendMachinePower();

        var steps = new PretendSteps(step =>
        {
            if (step == "Plan")
            {
                power.Sleep(TimeSpan.FromHours(6) + TimeSpan.FromMinutes(36));

                return new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "The Plan step could not be run: the agent's connection did not survive.",
                };
            }

            return PretendSteps.Fine(step);
        });

        var run = await RunToCompletion(steps, power: power);

        Assert.Equal(RunStepState.Failed, State(run, "Plan"));
        Assert.EndsWith(
            "The machine slept for 6h 36m during this step.", Step(run, "Plan").Detail);
    }

    [Fact]
    public async Task StartAsync_MachineSleptDuringAStep_RunGoesOn()
    {
        // The agent's process resumes at the wake, so nothing is restarted and the next step runs
        // as it would have without the sleep.
        var power = new PretendMachinePower();

        var steps = new PretendSteps(step =>
        {
            if (step == "Plan")
            {
                power.Sleep(TimeSpan.FromHours(6) + TimeSpan.FromMinutes(36));
            }

            return PretendSteps.Fine(step);
        });

        var run = await RunToCompletion(steps, power: power);

        Assert.Equal(RunState.Finished, run.State);
        Assert.Equal(["Plan", "Edit", "Review", "Check"], steps.Ran.ToArray());
    }

    [Fact]
    public async Task StartAsync_MachineSleptThroughTheSilence_DoesNotStop()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var power = new PretendMachinePower();
            var clock = new FakeTimeProvider();
            var steps = new SilentSteps(events);

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource(), events: events, power: power,
                runOptions: Silence(note: 1, stop: 2), time: clock);

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Sleep(TimeSpan.FromMinutes(2));
            clock.Advance(WellPastALook);

            // A wrong stop would land on the watch's own thread after the move returns.
            await Task.Delay(200);

            var running = store.Find(started.Id)!;

            Assert.Equal(RunState.Working, running.State);
            Assert.NotEqual("No word from the agent for 1 minute.", Step(running, "Plan").Detail);

            await Cleared(coordinator, started.Id);
        });
    }
}
