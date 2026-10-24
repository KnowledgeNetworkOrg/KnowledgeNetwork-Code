using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncCheckLoopTests : RunCoordinatorTestsBase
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
        landing.WasAsked.ShouldBeFalse();
        State(run, "Land").ShouldBe(RunStepState.Waiting);
    }

    [Fact]
    public async Task StartAsync_ListWithTwoChecks_RunsOneBlockAfterTheEdit()
    {
        // A list holds at most one Check and one Review, as the one sealed block.
        var steps = new PretendSteps(PretendSteps.Fine);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Check, RunStepKind.Land)));

        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Review"]);
        steps.RanAt.ToArray().ShouldBe([1, 2, 3, 4]);
        run.State.ShouldBe(RunState.Finished);
    }

    [Fact]
    public async Task StartAsync_CheckSaysBlocked_WaitsAtADecideWithoutAFix()
    {
        // A Check blocked by the machine runs no Fix: the run goes straight to the check loop's
        // Decide, whatever the round, because no fix can help.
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

            // The Decide sits directly after the Check: no Fix was inserted between them.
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
    public async Task StartAsync_CheckEnds_RecordsItsVerdict()
    {
        // The Check's answer is stored on its step, so a restart can tell a decision raised by a
        // blocked Check from one raised by a failed one without reading the Check's words back.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Fail, CheckVerdict.Pass))
                .WithWorkflows(NoReviewList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForEnd(store, started.Id);

            var checks = finished.Steps.Where(step => step.Kind == RunStepKind.Check).ToList();

            finished.State.ShouldBe(RunState.Finished);
            checks.Select(step => step.CheckVerdict).ShouldBe([CheckVerdict.Fail, CheckVerdict.Pass]);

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

        run.Steps.Select(step => step.Name).ShouldBe(["Prepare", "Plan", "Edit", "Check", "Fix", "Check", "Review", "Land"]);

        run.Steps.Skip(3).Take(3).Select(step => step.Kind).ShouldBe([RunStepKind.Check, RunStepKind.Edit, RunStepKind.Check]);

        run.Steps.Skip(3).Select(step => step.Stage).ShouldBe(
            [RunStage.Review, RunStage.Review, RunStage.Review, RunStage.Review, RunStage.Delivery]);

        // The tests run first, and the one review reads the change with its test Fix.
        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Fix", "Check", "Review"]);
        steps.RanAt.ToArray().ShouldBe([1, 2, 3, 4, 5, 6]);

        run.Steps[3].Detail.ShouldBe("The check step failed: check 1 fails. A fix and another check follow.");

        run.Steps[3].State.ShouldBe(RunStepState.FixRequested);
        run.Steps.Where((_, position) => position != 3).ShouldAllBe(step => step.State == RunStepState.Succeeded);
        run.State.ShouldBe(RunState.Finished);
        run.CurrentPosition.ShouldBeNull();
        landing.WasAsked.ShouldBeTrue();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLanding(landing)
                .WithEvents(events)
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Fix", "Check", "Fix", "Check", "Fix", "Check"]);

            waiting.Steps.Where(step => step.Kind == RunStepKind.Check).ShouldAllBe(check => check.State == RunStepState.FixRequested);

            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");
            var decide = waiting.Steps[decideAt];

            decide.Kind.ShouldBe(RunStepKind.Approve);
            decide.Performer.ShouldBe(RunPerformer.Person);
            decide.Origin.ShouldBe(RunStepOrigin.ReviewLoop);
            decide.BlockPart.ShouldBe(RunStepBlockPart.Tests);
            decide.Round.ShouldBe(3);
            decide.Stage.ShouldBe(waiting.Steps[decideAt - 1].Stage);
            decide.State.ShouldBe(RunStepState.Waiting);
            decide.StartedAt.ShouldNotBeNull();
            decide.Detail.ShouldBe("Three rounds of fixes did not make the check pass.");

            waiting.State.ShouldBe(RunState.Idle);
            landing.WasAsked.ShouldBeFalse();
            pullRequests.Closed.ShouldBeNull();
            events.Closed.ShouldNotContain(started.Id);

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

        run.Steps.Select(step => step.Name).ShouldBe(["Prepare", "Plan", "Edit", "Check", "Review", "Land"]);

        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check"]);
        State(run, "Check").ShouldBe(RunStepState.Failed);
        State(run, "Land").ShouldBe(RunStepState.Waiting);
        landing.WasAsked.ShouldBeFalse();
    }

    [Fact]
    public async Task StartAsync_CheckLoop_MarksItsRoundsAsTheReviewLoopsAndNeverAsTheCheckLoops()
    {
        var run = await RunToCompletion(Checking(CheckVerdict.Fail, CheckVerdict.Fail, CheckVerdict.Pass));

        run.State.ShouldBe(RunState.Finished);
        Marks(run, 3).ShouldBe([
                ("Check", W, null),
                ("Fix", RL, 1), ("Check", RL, 1),
                ("Fix", RL, 2), ("Check", RL, 2),
                ("Review", W, null),
                ("Land", W, null),
            ]);
        run.Steps.ShouldNotContain(step => step.Origin == CL);
    }

    [Fact]
    public async Task StartAsync_BlockStepsAdded_EachCarriesItsPart()
    {
        var run = await RunToCompletion(Checking(CheckVerdict.Fail, CheckVerdict.Pass));

        run.Steps.Select(step => step.BlockPart).ShouldBe(
            [
                null, null, null,
                RunStepBlockPart.Tests, RunStepBlockPart.Tests, RunStepBlockPart.Tests,
                RunStepBlockPart.Reviews, null,
            ]);
    }

    [Fact]
    public async Task StartAsync_CheckPassesAfterAFixThenReviewReturnsAFix_ChecksAgainAndReviewsTheTestFix()
    {
        // The block's order end to end: Check FAIL, a Fix, Check PASS, a Review that asks for a Fix,
        // the Review again, and since that Fix came after the Check passed, the Check once more.
        var reviews = 0;
        var checks = 0;

        var steps = new PretendSteps(step => step switch
        {
            "Check" => ++checks == 1
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "The check step failed: check 1 fails.",
                    Commit = "abcdef1234567890",
                    CheckVerdict = CheckVerdict.Fail,
                }
                : PretendSteps.Fine(step) with { CheckVerdict = CheckVerdict.Pass },
            "Review" => PretendSteps.Fine(step) with
            {
                Verdict = ++reviews == 1 ? ReviewVerdict.Revise : ReviewVerdict.Pass,
            },
            _ => PretendSteps.Fine(step),
        });

        var run = await RunToCompletion(steps);

        steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Fix", "Check", "Review", "Fix", "Review", "Check"]);
        run.State.ShouldBe(RunState.Finished);
        Marks(run, 3).ShouldBe([
                ("Check", W, null),
                ("Fix", RL, 1), ("Check", RL, 1),
                ("Review", W, null),
                ("Fix", RL, 2), ("Review", RL, 2),
                ("Check", RL, 2),
                ("Land", W, null),
            ]);
    }

    [Fact]
    public async Task StartAsync_CheckPauseBeforeTheFirstReview_OpensTheDraftWithTheReason()
    {
        // The block's first Check runs before the draft exists. A run that pauses there opens its
        // draft at the pause, where the Decide is the first Approve, and the person reads the reason
        // in the pull request's account while the run waits (#268, #194).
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
            pullRequests.Asked.Body.ShouldContain("Three rounds of fixes did not make the check pass.", Case.Sensitive);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_WorkflowCheckEditCheck_GetsOneBlockWithAFullTestLoop()
    {
        // Two Checks around an Edit become one block after the Edit, which gets all three Fixes,
        // then asks the person at its bound (#195).
        await WithFreshStore(async store =>
        {
            var steps = Checking(CheckVerdict.Fail);
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLanding(landing)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Check,
                    RunStepKind.Edit,
                    RunStepKind.Check,
                    RunStepKind.Land)))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            steps.Ran.ToArray().ShouldBe(["Plan", "Edit", "Check", "Fix", "Check", "Fix", "Check", "Fix", "Check"]);
            waiting.State.ShouldBe(RunState.Idle);
            landing.WasAsked.ShouldBeFalse();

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoReviewList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitForEnd(store, started.Id);

            var plan = stopped.Steps.Single(step => step.Kind == RunStepKind.Plan);

            plan.State.ShouldBe(RunStepState.Failed);
            plan.FilesCommittedApart.ShouldBe(["notes.md"]);

            await coordinator.DiscardAsync(started.Id);
        });
    }
}
