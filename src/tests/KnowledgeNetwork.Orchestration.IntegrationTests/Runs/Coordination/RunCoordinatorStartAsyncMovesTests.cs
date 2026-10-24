using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncMovesTests : RunCoordinatorTestsBase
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
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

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

            again.StartedFromStatus.ShouldBe("Todo");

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoReviewList())
                .WithEvents(events)
                .WithCommits(commits)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForClose(store, started.Id, events);

            finished.State.ShouldBe(RunState.Finished);

            var moves = store.Moves(started.Id);

            Tuples(moves).ShouldBe([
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
                (5, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (5, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded),
            ]);

            moves.Select(move => move.Number).ShouldBe(Enumerable.Range(1, moves.Count));

            // Prepare has no working copy to start from. Each later start reads the copy once, in
            // order, so the heads it was handed are the ones recorded.
            var starts = moves.Where(move => move.Event == StepEvent.Start).ToList();

            starts[0].BranchCommit.ShouldBeNull();
            starts.Skip(1).Select(move => move.BranchCommit).ShouldBe(["head-1", "head-2", "head-3", "head-4", "head-5"]);
            finished.Steps.Skip(1).Select(step => step.StartCommit).ShouldBe(["head-1", "head-2", "head-3", "head-4", "head-5"]);

            // A step's ending carries the commit it ended on; Land's is read after it published.
            moves[3].BranchCommit.ShouldBe("abcdef1234567890");
            moves[^1].BranchCommit.ShouldBe("head-6");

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

            Tuples(store.Moves(run.Id)).Where(move => move.PositionWhenWritten == 2).ShouldBe([(2, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (2, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)]);

            Step(run, "Edit").Detail.ShouldBe("The edit step failed: the agent finished but changed no files.");
            State(run, "Plan").ShouldBe(RunStepState.Succeeded);
            run.State.ShouldBe(RunState.Failed);

            // The steps after it stay waiting, and nothing moved them; the page draws a waiting step
            // of an ended run as skipped, so a run that failed at step three does not leave two steps
            // looking like they are coming.
            run.Steps.Skip(3).ShouldAllBe(step => step.State == RunStepState.Waiting);
            store.Moves(run.Id).ShouldNotContain(move => move.PositionWhenWritten > 2);

            // Check never ran, rather than running and being ignored.
            steps.Ran.ShouldNotContain("Check");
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

            Tuples(store.Moves(run.Id)).Where(move => move.PositionWhenWritten == 1).ShouldBe([(1, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (1, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)]);

            Step(run, "Plan").Detail.ShouldBe("The plan step could not be run: Something nobody expected.");
            store.Moves(run.Id).ShouldNotContain(move => move.PositionWhenWritten > 1);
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
                new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Prepare, RunStepKind.Land)));

            Tuples(store.Moves(run.Id)).Where(move => move.PositionWhenWritten == 2).ShouldBe([(2, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (2, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)]);

            run.Steps[2].Detail.ShouldBe("This tool cannot run a step of kind Prepare yet.");
            store.Moves(run.Id).ShouldNotContain(move => move.PositionWhenWritten > 2);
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

            Tuples(store.Moves(run.Id)).Where(move => move.PositionWhenWritten == 5).ShouldBe([(5, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (5, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)]);

            Step(run, "Land").Detail.ShouldBe("The branch could not be pushed to GitHub, so nothing was published.");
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

            Tuples(store.Moves(run.Id)).Where(move => move.PositionWhenWritten == 5).ShouldBe([(5, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (5, RunStepState.Running, StepEvent.Fail, RunStepState.Failed)]);

            Step(run, "Land").Detail.ShouldBe("The work could not be published: GitHub is down.");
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

            Tuples(store.Moves(run.Id)).ShouldBe([
                (0, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                (0, RunStepState.Running, StepEvent.Fail, RunStepState.Failed),
            ]);

            Step(run, "Prepare").Detail.ShouldBe("The repository name is not owner/name.");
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

            Tuples(store.Moves(run.Id)).Where(move => move.PositionWhenWritten == 1).ShouldBe([(1, RunStepState.Waiting, StepEvent.Fail, RunStepState.Failed)]);

            Step(run, "Plan").Detail.ShouldBe("The card could not be read: The brief went wrong.");
            store.Moves(run.Id).ShouldNotContain(move => move.PositionWhenWritten > 1);
        });
    }

    [Fact]
    public async Task StartAsync_CardWrittenByAnOutsideWriter_StopsBeforeTheFirstStepWithTheReason()
    {
        // An outside writer can edit the card after the owner puts it on the board, so the owner's
        // choice to add it is not enough: no agent is started on its words.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var steps = new PretendSteps(PretendSteps.Fine);
            var judge = new RecordingJudge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoReviewList())
                .WithEvents(events)
                .WithBriefs(new PretendBriefs(writtenByTrustedWriter: false))
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));

            steps.Ran.ShouldBeEmpty();
            Step(finished, "Plan").State.ShouldBe(RunStepState.Failed);
            Step(finished, "Plan").Detail.ShouldBe(
                "This card was written by someone outside the repository. Copy its text into a card of your own to run it.");
            Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == 1).ShouldBe([(1, RunStepState.Waiting, StepEvent.Fail, RunStepState.Failed)]);
            store.Moves(started.Id).ShouldNotContain(move => move.PositionWhenWritten > 1);

            // The judge would be asked after the board is told, so it is checked only once the
            // run's pass has unwound, which a discard waits for.
            (await coordinator.DiscardAsync(started.Id))!.Succeeded.ShouldBeTrue();
            judge.Calls.ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_CheckFailsWithRoundsLeft_RecordsRequestFix()
    {
        // E1: not an ending. The Check asked for a fix, and a Fix and a new Check follow it.
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Fail, CheckVerdict.Pass))
                .WithWorkflows(NoReviewList())
                .WithEvents(events)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForClose(store, started.Id, events);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps[3].State.ShouldBe(RunStepState.FixRequested);
            Tuples(store.Moves(started.Id)).ShouldContain((3, RunStepState.Running, StepEvent.RequestFix, RunStepState.FixRequested));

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
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Fail))
                .WithWorkflows(NoReviewList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            // The Decide, the block's Review still waiting, and Land follow the last Check.
            var last = waiting.Steps.Count - 4;
            var moves = store.Moves(started.Id);

            waiting.Steps[last].Kind.ShouldBe(RunStepKind.Check);
            waiting.Steps[last].State.ShouldBe(RunStepState.FixRequested);
            Tuples(moves).Where(move => move.PositionWhenWritten == last).ShouldBe([
                    (last, RunStepState.Waiting, StepEvent.Start, RunStepState.Running),
                    (last, RunStepState.Running, StepEvent.RequestFix, RunStepState.FixRequested),
                ]);

            var earlierChecks = Enumerable.Range(0, last).Where(position => waiting.Steps[position].Kind == RunStepKind.Check).ToList();

            earlierChecks.Count.ShouldBe(3);
            foreach (var position in earlierChecks)
            {
                Tuples(moves).ShouldContain((position, RunStepState.Running, StepEvent.RequestFix, RunStepState.FixRequested));
            }

            moves.ShouldNotContain(move => move.Event == StepEvent.Fail);
            waiting.State.ShouldBe(RunState.Idle);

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass))
                .WithEvents(events)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForClose(store, started.Id, events);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps[4].Kind.ShouldBe(RunStepKind.Review);
            finished.Steps[4].State.ShouldBe(RunStepState.Succeeded);
            Tuples(store.Moves(started.Id)).Where(move => move.PositionWhenWritten == 4).ShouldBe([(4, RunStepState.Waiting, StepEvent.Start, RunStepState.Running), (4, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded)]);

            // What it asked for came next: a Fix, then a new Review.
            finished.Steps.Skip(5).Take(2).Select(step => step.Name).ShouldBe(["Fix", "Review"]);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LandedCommitCannotBeRead_RecordsTheLandingWithoutIt()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var factory = new RecordingLoggerFactory();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoReviewList())
                .WithReporter(new PretendReporter())
                .WithEvents(events)
                .WithCommits(new HeadsThatStop(6, () => throw new InvalidOperationException("git could not be run.")))
                .WithLoggerFactory(factory)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var landed = await WaitForClose(store, started.Id, events);

            landed.State.ShouldBe(RunState.Finished);
            landed.PullRequestNumber.ShouldBe(50);
            Step(landed, "Land").Commit.ShouldBeNull();
            Tuples(store.Moves(started.Id))[^1].ShouldBe((5, RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded));
            factory.EntriesOf<StepCommitPoints>().ShouldContain(entry => entry.Message.Contains("could not read the commit it landed at"));
        });
    }

    private static async Task<Run> RunAndKeep(
        WatchedRunStore store,
        IAgentStepRunner steps,
        IWorkflowSource workflows,
        ILandingStep? landing = null,
        IWorkspaceProvider? workspaces = null,
        ITaskBriefBuilder? briefs = null)
    {
        var events = new PretendEventHub();

        var builder = new RunCoordinatorBuilder(store)
            .WithAgentSteps(steps)
            .WithWorkflows(workflows)
            .WithEvents(events);

        // Only what the test gave; the builder's quiet stand-in fills the rest.
        if (landing is not null)
        {
            builder.WithLanding(landing);
        }

        if (workspaces is not null)
        {
            builder.WithWorkspaces(workspaces);
        }

        if (briefs is not null)
        {
            builder.WithBriefs(briefs);
        }

        using var coordinator = builder.Build();

        var started = await coordinator.StartAsync(Request());

        return await WaitForClose(store, started.Id, events);
    }
}
