using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncBlockCheckTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_CheckSaysBlocked_WaitsAtADecideWithoutAFix()
    {
        // The loop's blocked answer really reaches the walk: the Decide sits directly after the Check,
        // with the board sentence the loop wrote and no Fix inserted between them.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Blocked))
                .WithLanding(landing)
                .WithWorkflows(NoReviewList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var checkAt = waiting.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Check);
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            waiting.Steps[checkAt].State.ShouldBe(RunStepState.FixRequested);
            waiting.Steps[checkAt].CheckVerdict.ShouldBe(CheckVerdict.Blocked);
            Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == checkAt).ShouldBe([
                    (checkAt, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (checkAt, RunStepState.Running, StepEvent.RequestFix, RunStepState.FixRequested),
                ]);

            decideAt.ShouldBe(checkAt + 1);
            waiting.Steps[decideAt].Origin.ShouldBe(RunStepOrigin.ReviewLoop);
            waiting.Steps[decideAt].BlockPart.ShouldBe(RunStepBlockPart.Tests);
            waiting.Steps[decideAt].Round.ShouldBe(0);
            waiting.Steps[decideAt].Detail.ShouldBe("The check was blocked by something outside the change, so no fix was tried.");
            waiting.State.ShouldBe(RunState.Idle);
            landing.WasAsked.ShouldBeFalse();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckPauseBeforeTheFirstReview_RebuildsTheDraftWithTheReason()
    {
        // The plan pushes before the block's first Check, so the draft is already open at the pause.
        // Its description is rebuilt there, so the person reads the reason while it waits.
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Fail))
                .WithWorkflows(NoReviewList())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            pullRequests.Asked.ShouldNotBeNull();
            pullRequests.Asked.Draft.ShouldBeTrue();
            waiting.PullRequestNumber.ShouldBe(50);
            pullRequests.Updated[^1].Body.ShouldContain(
                "Three rounds of fixes did not make the check pass.", Case.Sensitive);

            // The failed Check's own board sentence ends with what the loop added, joined on by the walk.
            waiting.Steps.First(step => step.Kind == RunStepKind.Check).Detail.ShouldEndWith("A fix and another check follow.");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckLeavesFiles_StoresThemOnItsStep()
    {
        // The step runner names what a Check left behind; the coordinator must carry that onto the
        // stored step, because the pull request's description reads it from there and nowhere else.
        await WithFreshStore(async store =>
        {
            var steps = new ShapedSteps((run, position) =>
                run.Steps[position].Kind == RunStepKind.Check
                    ? PretendSteps.Fine("Check") with
                    {
                        CheckVerdict = CheckVerdict.Pass,
                        FilesCommittedApart = ["notes.md"],
                    }
                    : PretendSteps.Fine(run.Steps[position].Name));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoReviewList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps.Single(step => step.Kind == RunStepKind.Check).FilesCommittedApart.ShouldBe(["notes.md"]);
            foreach (var step in finished.Steps.Where(step => step.Kind != RunStepKind.Check))
            {
                step.FilesCommittedApart.ShouldBeEmpty();
            }

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepFailsLeavingFiles_StoresThemOnItsStep()
    {
        // The same on the way a failed step stops the run: what it left is still named on it.
        await WithFreshStore(async store =>
        {
            var steps = new ShapedSteps((run, position) =>
                run.Steps[position].Kind == RunStepKind.Plan
                    ? new AgentStepResult
                    {
                        Succeeded = false,
                        Detail = "The plan step failed.",
                        Commit = "abcdef1234567890",
                        FilesCommittedApart = ["notes.md"],
                    }
                    : PretendSteps.Fine(run.Steps[position].Name));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoReviewList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitForEnd(store, started.Id);

            var plan = stopped.Steps.Single(step => step.Kind == RunStepKind.Plan);

            plan.State.ShouldBe(RunStepState.Failed);
            plan.FilesCommittedApart.ShouldBe(["notes.md"]);

            await Cleared(coordinator, started.Id);
        });
    }
}
