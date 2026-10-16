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
    public async Task StartAsync_CheckFails_NeverAsksLanding()
    {
        var landing = new PretendLanding();

        var steps = new PretendSteps(step => step == "Check"
            ? new AgentStepResult { Succeeded = false, Detail = "The check step failed: two tests fail." }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps, landing);

        // The step that makes work public is never even reached. Landing refuses on its own
        // account as well, but a run that failed should not get as far as asking.
        Assert.False(landing.WasAsked);
        Assert.Equal(RunStepState.Waiting, State(run, "Land"));
    }

    [Fact]
    public async Task StartAsync_ListWithTwoChecks_RunsCheckAtEachPosition()
    {
        var steps = new PretendSteps(PretendSteps.Fine);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Check, RunStepKind.Check, RunStepKind.Land)));

        Assert.Equal(["Plan", "Check", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3], steps.RanAt.ToArray());
        Assert.Equal(RunState.Finished, run.State);
    }

    [Fact]
    public async Task StartAsync_CheckSaysBlocked_WaitsAtADecideWithoutAFix()
    {
        // A Check blocked by the machine runs no Fix: the run goes straight to the check loop's
        // Decide, whatever the round, because no fix can help.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();

            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Blocked), new PretendPersonSteps(), landing,
                new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var checkAt = waiting.Steps.ToList().FindIndex(step => step.Kind == RunStepKind.Check);
            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            Assert.Equal(RunStepState.FixRequested, waiting.Steps[checkAt].State);
            Assert.Equal(CheckVerdict.Blocked, waiting.Steps[checkAt].CheckVerdict);
            Assert.Equal(
                [
                    (checkAt, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (checkAt, RunStepState.Running, StepEvent.RequestFix, RunStepState.FixRequested),
                ],
                Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == checkAt));

            // The Decide sits directly after the Check: no Fix was inserted between them.
            Assert.Equal(checkAt + 1, decideAt);
            Assert.Equal(RunStepOrigin.CheckLoop, waiting.Steps[decideAt].Origin);
            Assert.Equal(0, waiting.Steps[decideAt].Round);
            Assert.Equal(
                "The check was blocked by something outside the change, so no fix was tried.",
                waiting.Steps[decideAt].Detail);
            Assert.Equal(RunState.Idle, waiting.State);
            Assert.False(landing.WasAsked);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckEnds_RecordsItsVerdict()
    {
        // The Check's answer is stored on its step, so a restart can tell a decision raised by a
        // blocked Check from one raised by a failed one without reading the Check's words back.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Fail, CheckVerdict.Pass), new PretendPersonSteps(),
                new PretendLanding(), new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForEnd(store, started.Id);

            var checks = finished.Steps.Where(step => step.Kind == RunStepKind.Check).ToList();

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal([CheckVerdict.Fail, CheckVerdict.Pass], checks.Select(step => step.CheckVerdict));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckFailsThenPasses_InsertsOneFixAndCheck()
    {
        // A Check that says FAIL is fixed and checked again, directly after it and in its stage,
        // and a PASS ends the loop. The failed Check is recorded as fix requested, which is not failed,
        // so the run can still land; its sentence says what comes next.
        var steps = Checking(CheckVerdict.Fail, CheckVerdict.Pass);
        var landing = new PretendLanding();

        var run = await RunToCompletion(steps, landing);

        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Review", "Check", "Fix", "Check", "Land"],
            run.Steps.Select(step => step.Name));

        Assert.Equal(
            [RunStepKind.Check, RunStepKind.Edit, RunStepKind.Check],
            run.Steps.Skip(4).Take(3).Select(step => step.Kind));

        Assert.Equal(
            [RunStage.Review, RunStage.Review, RunStage.Review, RunStage.Delivery],
            run.Steps.Skip(4).Select(step => step.Stage));

        Assert.Equal(["Plan", "Edit", "Review", "Check", "Fix", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3, 4, 5, 6], steps.RanAt.ToArray());

        Assert.Equal(
            "The check step failed: check 1 fails. A fix and another check follow.",
            run.Steps[4].Detail);

        Assert.Equal(RunStepState.FixRequested, run.Steps[4].State);
        Assert.All(
            run.Steps.Where((_, position) => position != 4),
            step => Assert.Equal(RunStepState.Succeeded, step.State));
        Assert.Equal(RunState.Finished, run.State);
        Assert.Null(run.CurrentPosition);
        Assert.True(landing.WasAsked);
    }

    [Fact]
    public async Task StartAsync_CheckNeverPasses_WaitsAtADecideAfterTheThirdFixIsChecked()
    {
        // Three fixes, then the Check after the third stops the run at a Decide rather than failing
        // it (#195): every Check is fix requested, the Decide carries the check loop's origin and
        // round, the run is idle, and the draft and transcript stay open.
        await WithFreshStore(async store =>
        {
            var steps = Checking(CheckVerdict.Fail);
            var landing = new PretendLanding();
            var pullRequests = new PretendPullRequests();
            var events = new PretendEventHub();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), landing,
                new PretendWorkspaces(), new DefaultWorkflowSource(),
                events: events, pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Assert.Equal(
                ["Plan", "Edit", "Review", "Check", "Fix", "Check", "Fix", "Check", "Fix", "Check"],
                steps.Ran.ToArray());

            Assert.All(
                waiting.Steps.Where(step => step.Kind == RunStepKind.Check),
                check => Assert.Equal(RunStepState.FixRequested, check.State));

            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");
            var decide = waiting.Steps[decideAt];

            Assert.Equal(RunStepKind.Approve, decide.Kind);
            Assert.Equal(RunPerformer.Person, decide.Performer);
            Assert.Equal(RunStepOrigin.CheckLoop, decide.Origin);
            Assert.Equal(3, decide.Round);
            Assert.Equal(waiting.Steps[decideAt - 1].Stage, decide.Stage);
            Assert.Equal(RunStepState.Waiting, decide.State);
            Assert.NotNull(decide.StartedAt);
            Assert.Equal("Three rounds of fixes did not make the check pass.", decide.Detail);

            Assert.Equal(RunState.Idle, waiting.State);
            Assert.False(landing.WasAsked);
            Assert.Null(pullRequests.Closed);
            Assert.DoesNotContain(started.Id, events.Closed);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckGivesNoVerdict_FailsWithoutInserting()
    {
        // Only a FAIL is retried. A check that said neither PASS nor FAIL fails the run at once,
        // because running it again would not change anything.
        var steps = Checking(verdicts: null);
        var landing = new PretendLanding();

        var run = await RunToCompletion(steps, landing);

        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Review", "Check", "Land"],
            run.Steps.Select(step => step.Name));

        Assert.Equal(["Plan", "Edit", "Review", "Check"], steps.Ran.ToArray());
        Assert.Equal(RunStepState.Failed, State(run, "Check"));
        Assert.Equal(RunStepState.Waiting, State(run, "Land"));
        Assert.False(landing.WasAsked);
    }

    [Fact]
    public async Task StartAsync_CheckLoop_MarksItsRounds()
    {
        var run = await RunToCompletion(Checking(CheckVerdict.Fail, CheckVerdict.Fail, CheckVerdict.Pass));

        Assert.Equal(RunState.Finished, run.State);
        Assert.Equal(
            [
                ("Check", W, null),
                ("Fix", CL, 1), ("Check", CL, 1),
                ("Fix", CL, 2), ("Check", CL, 2),
                ("Land", W, null),
            ],
            Marks(run, 4));
    }

    [Fact]
    public async Task StartAsync_CheckPauseWithoutAReview_OpensTheDraftWithTheReason()
    {
        // A run with no Review or approval opens its draft at a check pause: the Decide the pause
        // inserts is the run's first Approve, so it is the boundary, and the person reads the reason
        // in the pull request's account while the run waits there (#268, #194).
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Fail), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            Assert.NotNull(pullRequests.Asked);
            Assert.True(pullRequests.Asked.Draft);
            Assert.Equal(50, waiting.PullRequestNumber);
            Assert.Contains("Three rounds of fixes did not make the check pass.", pullRequests.Asked.Body);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_WorkflowCheckEditCheck_GetsAFullCheckLoop()
    {
        // The workflow's Edit between two Checks is not a round the Check loop spent, so the second
        // Check gets all three Fixes, then asks the person at its bound (#195).
        await WithFreshStore(async store =>
        {
            var steps = Checking(CheckVerdict.Pass, CheckVerdict.Fail);
            var landing = new PretendLanding();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), landing, new PretendWorkspaces(),
                new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Check,
                    RunStepKind.Edit,
                    RunStepKind.Check,
                    RunStepKind.Land)));

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            Assert.Equal(
                ["Plan", "Check", "Edit", "Check", "Fix", "Check", "Fix", "Check", "Fix", "Check"],
                steps.Ran.ToArray());
            Assert.Equal(RunState.Idle, waiting.State);
            Assert.False(landing.WasAsked);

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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                NoReviewList());

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForEnd(store, started.Id);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(["notes.md"], finished.Steps.Single(step => step.Kind == RunStepKind.Check).FilesCommittedApart);
            Assert.All(
                finished.Steps.Where(step => step.Kind != RunStepKind.Check),
                step => Assert.Empty(step.FilesCommittedApart));

            await coordinator.DiscardAsync(started.Id);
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

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                NoReviewList());

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitForEnd(store, started.Id);

            var plan = stopped.Steps.Single(step => step.Kind == RunStepKind.Plan);

            Assert.Equal(RunStepState.Failed, plan.State);
            Assert.Equal(["notes.md"], plan.FilesCommittedApart);

            await coordinator.DiscardAsync(started.Id);
        });
    }
}
