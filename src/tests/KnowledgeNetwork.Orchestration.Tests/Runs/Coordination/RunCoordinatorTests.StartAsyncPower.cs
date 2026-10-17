using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.Coordination;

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

        Step(run, "Plan").Detail.ShouldBe("The Plan step went fine. The machine slept for 6h 36m during this step.");
        // Each step is measured from its own start, so the steps after the sleep say nothing.
        (Step(run, "Edit").Detail ?? "").ShouldNotContain("slept", Case.Sensitive);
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

        Step(run, "Plan").Detail.ShouldEndWith(" The machine slept for 45m during this step.", Case.Sensitive);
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

        (Step(run, "Plan").Detail ?? "").ShouldNotContain("slept", Case.Sensitive);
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

        State(run, "Plan").ShouldBe(RunStepState.Failed);
        Step(run, "Plan").Detail.ShouldEndWith("The machine slept for 6h 36m during this step.", Case.Sensitive);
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

        run.State.ShouldBe(RunState.Finished);
        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Review", "Check"]);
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithEvents(events)
                .WithRunOptions(Silence(note: 1, stop: 2))
                .WithPower(power)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Sleep(TimeSpan.FromMinutes(2));
            clock.Advance(WellPastALook);

            // A wrong stop would land on the watch's own thread after the move returns.
            await Task.Delay(200);

            var running = store.Find(started.Id)!;

            running.State.ShouldBe(RunState.Working);
            Step(running, "Plan").Detail.ShouldNotBe("No word from the agent for 1 minute.");

            await Cleared(coordinator, started.Id);
        });
    }
}
