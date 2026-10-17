using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.Coordination;

public sealed partial class RunCoordinatorTests
{
    [Fact]
    public async Task StartAsync_StepRunsOutOfAllowance_RecordsStartThenRunOutOfAllowance()
    {
        // B5 since 2026-10-02 (#197): the step is interrupted by its own event, so the board reads
        // the grey state and #200 can tell an allowance interruption apart from the tool stopping.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            var steps = new PretendSteps(step => step == "Edit"
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "Interrupted because the account's allowance ran out. Nothing is wrong "
                        + "with the work; retry the run once the allowance resets.",
                    Outcome = AgentOutcome.OutOfAllowance,
                }
                : PretendSteps.Fine(step));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoReviewList())
                .WithEvents(events)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == 2).ShouldBe([
                    (2, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (2, RunStepState.Running, StepEvent.RunOutOfAllowance, RunStepState.Interrupted),
                ]);

            stopped.State.ShouldBe(RunState.Interrupted);
            stopped.Steps.Skip(3).ShouldAllBe(step => step.State == RunStepState.Waiting);
            store.Moves(started.Id).ShouldNotContain(move => move.PositionWhenWritten > 2);
            steps.Ran.ShouldNotContain("Check");

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepRunsOutOfAllowance_DoesNotTellTheBoard()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();
            var events = new PretendEventHub();
            var logger = new RecordingLogger<RunCoordinator>();

            var steps = new PretendSteps(step => step == "Edit"
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "Interrupted because the account's allowance ran out. Nothing is wrong "
                        + "with the work; retry the run once the allowance resets.",
                    Outcome = AgentOutcome.OutOfAllowance,
                }
                : PretendSteps.Fine(step));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoReviewList())
                .WithReporter(reporter)
                .WithEvents(events)
                .WithLogger(logger)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            // Started is the only thing the board was told: an allowance ending is not the card failing.
            reporter.Told.ShouldBe(new[] { RunMoment.Started });
            logger.Entries.ShouldContain(entry => entry.Message.Contains("ran out of allowance at")
                    && entry.Message.Contains("so the board was not told"));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepRunsOutOfAllowanceAfterTheDraftOpened_LeavesItOpenAndSaysSo()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var events = new PretendEventHub();

            var steps = new PretendSteps(step => step == "Edit"
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "Interrupted because the account's allowance ran out. Nothing is wrong "
                        + "with the work; retry the run once the allowance resets.",
                    Outcome = AgentOutcome.OutOfAllowance,
                }
                : PretendSteps.Fine(step));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Review,
                    RunStepKind.Edit,
                    RunStepKind.Land)))
                .WithEvents(events)
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            // The draft is left open for a retry to pick up, and the step's sentence says so.
            pullRequests.Closed.ShouldBeNull();
            Step(stopped, "Edit").Detail.ShouldEndWith("Its draft pull request was left open.", Case.Sensitive);
            events.Closed.ShouldContain(stopped.Id);

            await coordinator.DiscardAsync(started.Id);
        });
    }
}
