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
    /// <summary>
    /// A card run again while earlier runs of it are on the board sits where they moved it, so the
    /// column to go back to is the earliest recorded one, not the column the card was in.
    /// </summary>
    [Fact]
    public async Task StartAsync_EarlierRunsOfTheCardOnTheBoard_KeepsTheEarliestStartingColumn()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var now = DateTimeOffset.UtcNow;

            // The oldest was stored before columns were recorded, so it has none to give.
            StoredRuns.AddWithMoves(store, FinishedRunWithCard("aaaaaa01") with
            {
                StartedFromStatus = null,
                StartedAt = now.AddHours(-3),
            });
            StoredRuns.AddWithMoves(store, FinishedRunWithCard("aaaaaa02") with
            {
                StartedFromStatus = "Todo",
                StartedAt = now.AddHours(-2),
            });
            StoredRuns.AddWithMoves(store, FinishedRunWithCard("aaaaaa03") with
            {
                StartedFromStatus = "In progress",
                StartedAt = now.AddHours(-1),
            });

            var again = await coordinator.StartAsync(
                Request() with { ItemId = "PVTI_abc123", StartedFromStatus = "In review" });

            Assert.Equal("Todo", again.StartedFromStatus);

            await Cleared(coordinator, again.Id);
        });
    }

    [Fact]
    public async Task StartAsync_EveryStepSucceeds_RecordsEveryMoveInOrder()
    {
        // Every state change is a recorded move, and every start after Prepare carries the commit
        // the working copy stood at that moment (STEP_MOVES_SPEC.md §3).
        await WithFreshStore(async store =>
        {
            var commits = new CountingCommits();
            var events = new PretendEventHub();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), events: events, commits: commits);

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Finished, finished.State);

            var moves = store.Moves(started.Id);

            Assert.Equal(
            [
                (0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (0, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded),
                (1, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (1, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded),
                (2, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (2, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded),
                (3, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (3, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded),
                (4, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (4, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded),
            ],
            Tuples(moves));

            Assert.Equal(Enumerable.Range(1, moves.Count), moves.Select(move => move.Number));

            // Prepare has no working copy to start from. Each later start reads the copy once, in
            // order, so the heads it was handed are the ones recorded.
            var starts = moves.Where(move => move.Event == StepEvent.Start).ToList();

            Assert.Null(starts[0].BranchCommit);
            Assert.Equal(["head-1", "head-2", "head-3", "head-4"], starts.Skip(1).Select(move => move.BranchCommit));
            Assert.Equal(
                ["head-1", "head-2", "head-3", "head-4"],
                finished.Steps.Skip(1).Select(step => step.StartCommit));

            // A step's ending carries the commit it ended on; Land's is read after it published.
            Assert.Equal("abcdef1234567890", moves[3].BranchCommit);
            Assert.Equal("head-5", moves[^1].BranchCommit);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepReportsFailure_RecordsStartThenFail()
    {
        // A1–A4, B3 and B7 all reach the coordinator as a step that did not succeed, with the
        // sentence the step runner wrote.
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(step => step == "Edit"
                ? new AgentStepResult { Succeeded = false, Detail = "The edit step failed: the agent finished but changed no files." }
                : PretendSteps.Fine(step));

            var run = await RunAndKeep(store, steps, NoReviewList());

            Assert.Equal(
                [(2, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (2, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)],
                Tuples(store.Moves(run.Id)).Where(move => move.PositionWhenWritten == 2));

            Assert.Equal("The edit step failed: the agent finished but changed no files.", Step(run, "Edit").Detail);
            Assert.Equal(RunStepState.Succeeded, State(run, "Plan"));
            Assert.Equal(RunState.Failed, run.State);

            // The steps after it stay waiting, and nothing moved them; the page draws a waiting step
            // of an ended run as skipped, so a run that failed at step three does not leave two steps
            // looking like they are coming.
            Assert.All(run.Steps.Skip(3), step => Assert.Equal(RunStepState.Waiting, step.State));
            Assert.DoesNotContain(store.Moves(run.Id), move => move.PositionWhenWritten > 2);

            // Check never ran, rather than running and being ignored.
            Assert.DoesNotContain("Check", steps.Ran);
        });
    }

    [Fact]
    public async Task StartAsync_StepThrows_RecordsStartThenFail()
    {
        // B6: anything the tool did not expect while running the step.
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(step => step == "Plan"
                ? throw new InvalidOperationException("Something nobody expected.")
                : PretendSteps.Fine(step));

            var run = await RunAndKeep(store, steps, NoReviewList());

            Assert.Equal(
                [(1, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (1, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)],
                Tuples(store.Moves(run.Id)).Where(move => move.PositionWhenWritten == 1));

            Assert.Equal("The plan step could not be run: Something nobody expected.", Step(run, "Plan").Detail);
            Assert.DoesNotContain(store.Moves(run.Id), move => move.PositionWhenWritten > 1);
        });
    }

    [Fact]
    public async Task StartAsync_StepOfAKindItCannotRun_RecordsStartThenFail()
    {
        // B4: a list with a kind the tool cannot run in the middle of it.
        await WithFreshStore(async store =>
        {
            var run = await RunAndKeep(
                store,
                new PretendSteps(PretendSteps.Fine),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Prepare, RunStepKind.Land)));

            Assert.Equal(
                [(2, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (2, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)],
                Tuples(store.Moves(run.Id)).Where(move => move.PositionWhenWritten == 2));

            Assert.Equal("This tool cannot run a step of kind Prepare yet.", run.Steps[2].Detail);
            Assert.DoesNotContain(store.Moves(run.Id), move => move.PositionWhenWritten > 2);
        });
    }

    [Fact]
    public async Task StartAsync_LandingRefuses_RecordsStartThenFail()
    {
        // A5: publishing was refused.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding(new LandingResult
            {
                Succeeded = false,
                Detail = "The branch could not be pushed to GitHub, so nothing was published.",
            });

            var run = await RunAndKeep(store, new PretendSteps(PretendSteps.Fine), NoReviewList(), landing);

            Assert.Equal(
                [(4, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (4, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)],
                Tuples(store.Moves(run.Id)).Where(move => move.PositionWhenWritten == 4));

            Assert.Equal("The branch could not be pushed to GitHub, so nothing was published.", Step(run, "Land").Detail);
        });
    }

    [Fact]
    public async Task StartAsync_LandingThrows_RecordsStartThenFail()
    {
        // A5: publishing went wrong.
        await WithFreshStore(async store =>
        {
            var run = await RunAndKeep(
                store, new PretendSteps(PretendSteps.Fine), NoReviewList(), new ThrowingLanding("GitHub is down."));

            Assert.Equal(
                [(4, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (4, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)],
                Tuples(store.Moves(run.Id)).Where(move => move.PositionWhenWritten == 4));

            Assert.Equal("The work could not be published: GitHub is down.", Step(run, "Land").Detail);
        });
    }

    [Fact]
    public async Task StartAsync_PrepareFails_RecordsFailOnTheRunningPrepare()
    {
        // B1: Prepare is already running when the run is created, so its failure is one move.
        await WithFreshStore(async store =>
        {
            var run = await RunAndKeep(
                store,
                new PretendSteps(PretendSteps.Fine),
                NoReviewList(),
                workspaces: new RefusingWorkspaces("The repository name is not owner/name."));

            Assert.Equal(
            [
                (0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (0, RunStepState.Running, StepEvent.Fail, RunStepState.Failed),
            ],
            Tuples(store.Moves(run.Id)));

            Assert.Equal("The repository name is not owner/name.", Step(run, "Prepare").Detail);
        });
    }

    [Fact]
    public async Task StartAsync_BriefThrowsWhileTheToolRuns_RecordsFailFromWaiting()
    {
        // B2: charged to the step the run was about to take, which never started.
        await WithFreshStore(async store =>
        {
            var run = await RunAndKeep(
                store,
                new PretendSteps(PretendSteps.Fine),
                NoReviewList(),
                briefs: new ThrowingBriefs(() => throw new InvalidOperationException("The brief went wrong.")));

            Assert.Equal(
                [(1, RunStepState.Waiting, StepEvent.Fail, RunStepState.Failed)],
                Tuples(store.Moves(run.Id)).Where(move => move.PositionWhenWritten == 1));

            Assert.Equal("The card could not be read: The brief went wrong.", Step(run, "Plan").Detail);
            Assert.DoesNotContain(store.Moves(run.Id), move => move.PositionWhenWritten > 1);
        });
    }

    [Fact]
    public async Task StartAsync_CheckFailsWithRoundsLeft_RecordsRequestFix()
    {
        // E1: not an ending. The Check asked for a fix, and a Fix and a new Check follow it.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Fail, CheckVerdict.Pass), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), events: events);

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(RunStepState.FixRequested, finished.Steps[3].State);
            Assert.Contains(
                (3, RunStepState.Running, StepEvent.RequestFix, RunStepState.FixRequested),
                Tuples(store.Moves(started.Id)));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckFailsWithNoRoundsLeft_RecordsRequestFixAndWaitsAtADecide()
    {
        // E3: the last round's Check moves past with a RequestFix rather than a Fail, and a Decide
        // follows it; every Check before it asked for a fix too.
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, Checking(CheckVerdict.Fail), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

            var last = waiting.Steps.Count - 3;
            var moves = store.Moves(started.Id);

            Assert.Equal(RunStepKind.Check, waiting.Steps[last].Kind);
            Assert.Equal(RunStepState.FixRequested, waiting.Steps[last].State);
            Assert.Equal(
                [
                    (last, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (last, RunStepState.Running, StepEvent.RequestFix, RunStepState.FixRequested),
                ],
                Tuples(moves).Where(move => move.PositionWhenWritten == last));

            var earlierChecks = Enumerable.Range(0, last).Where(position => waiting.Steps[position].Kind == RunStepKind.Check).ToList();

            Assert.Equal(3, earlierChecks.Count);
            Assert.All(earlierChecks, position => Assert.Contains(
                (position, RunStepState.Running, StepEvent.RequestFix, RunStepState.FixRequested), Tuples(moves)));

            Assert.DoesNotContain(moves, move => move.Event == StepEvent.Fail);
            Assert.Equal(RunState.Idle, waiting.State);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewAsksForFixes_RecordsFinish()
    {
        // E2: not an ending. The Review did its job, and a Fix and a new Review follow it.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            using var coordinator = Coordinated(
                store, Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass), new PretendPersonSteps(),
                new PretendLanding(), new PretendWorkspaces(), new DefaultWorkflowSource(), events: events);

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(RunStepKind.Review, finished.Steps[3].Kind);
            Assert.Equal(RunStepState.Succeeded, finished.Steps[3].State);
            Assert.Equal(
                [(3, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (3, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded)],
                Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == 3));

            // What it asked for came next: a Fix, then a new Review.
            Assert.Equal(["Fix", "Review"], finished.Steps.Skip(4).Take(2).Select(step => step.Name));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LandedCommitCannotBeRead_RecordsTheLandingWithoutIt()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var logger = new RecordingLogger<RunCoordinator>();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), NoReviewList(), new PretendReporter(), events, logger: logger,
                commits: new HeadsThatStop(5, () => throw new InvalidOperationException("git could not be run.")));

            var started = await coordinator.StartAsync(Request());
            var landed = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            Assert.Equal(RunState.Finished, landed.State);
            Assert.Equal(50, landed.PullRequestNumber);
            Assert.Null(Step(landed, "Land").Commit);
            Assert.Equal(
                (4, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded), Tuples(store.Moves(started.Id))[^1]);
            Assert.Contains(logger.Entries, entry => entry.Message.Contains("could not read the commit it landed at"));
        });
    }

    private static async Task<Run> RunAndKeep(
        SqliteRunStore store,
        IAgentStepRunner steps,
        IWorkflowSource workflows,
        ILandingStep? landing = null,
        IWorkspaceProvider? workspaces = null,
        ITaskBriefBuilder? briefs = null)
    {
        var events = new PretendEventHub();

        using var coordinator = Coordinated(
            store, steps, new PretendPersonSteps(), landing ?? new PretendLanding(),
            workspaces ?? new PretendWorkspaces(), workflows, events: events, briefs: briefs);

        var started = await coordinator.StartAsync(Request());

        return await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));
    }
}
