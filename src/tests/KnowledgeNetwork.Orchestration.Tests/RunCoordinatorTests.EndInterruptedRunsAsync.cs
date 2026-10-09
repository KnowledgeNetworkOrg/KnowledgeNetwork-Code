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
    /// The startup visit that ends whatever a restart left mid-step. No agent survives a
    /// restart, so a run left "running" would otherwise sit that way forever.
    /// </summary>
    [Fact]
    public async Task EndInterruptedRunsAsync_StepRunning_InterruptsItAndLeavesTheRestWaiting()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter);

            var run = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Starting(1);

            StoredRuns.AddWithMoves(store, run);

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(run.Id)!;

            // C2: found at the next start.
            Assert.Equal(RunState.Interrupted, after.State);
            Assert.Equal(RunStepState.Succeeded, State(after, "Prepare"));
            Assert.Equal(RunStepState.Interrupted, State(after, "Plan"));
            Assert.Equal(
                "The tool was stopped before this step finished.",
                Step(after, "Plan").Detail);
            Assert.Equal(
                (1, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted),
                Tuples(store.Moves(run.Id))[^1]);

            // The steps after it stay waiting, with no move; the page draws a waiting step of an
            // ended run as skipped, so a step nobody will now reach does not look like it is coming.
            Assert.Equal(RunStepState.Waiting, State(after, "Edit"));
            Assert.Equal(RunStepState.Waiting, State(after, "Check"));
            Assert.Equal(RunStepState.Waiting, State(after, "Land"));

            // Moving a card because a machine had a bad minute is worse than leaving it where its
            // owner put it, so the board is never told about this.
            Assert.Empty(reporter.Told);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_FinishedRun_LeavesItUnchanged()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter);

            var finished = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .Succeeded(3, "Reviewed the change: PASS.")
                .Succeeded(4, "The checks passed.")
                .Succeeded(5, "Pushed the branch and opened pull request #50.") with
            {
                PullRequestNumber = 50,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
            };

            StoredRuns.AddWithMoves(store, finished);

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(finished.Id)!;

            Assert.Equal(RunState.Finished, after.State);
            Assert.Equal(50, after.PullRequestNumber);
            Assert.Equal("https://github.com/someone/some-repo/pull/50", after.PullRequestUrl);

            foreach (var step in after.Steps)
            {
                Assert.Equal(RunStepState.Succeeded, step.State);
            }

            Assert.Empty(reporter.Told);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_Always_ClosesEveryTranscript()
    {
        await WithFreshStore(async store =>
        {
            var hub = new PretendEventHub();

            using var coordinator = NewCoordinator(store, events: hub);

            var running = NewStoredRun("aaaaaaaa").Succeeded(0, "Copied the repository and cut a branch.").Starting(1);
            var finished = NewStoredRun("bbbbbbbb")
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .Succeeded(3, "Reviewed the change: PASS.")
                .Succeeded(4, "The checks passed.")
                .Succeeded(5, "Pushed the branch and opened pull request #50.");

            StoredRuns.AddWithMoves(store, running);
            StoredRuns.AddWithMoves(store, finished);

            await coordinator.EndInterruptedRunsAsync();

            Assert.Contains(running.Id, hub.Closed);
            Assert.Contains(finished.Id, hub.Closed);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_EmptyStore_DoesNothing()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter);

            await coordinator.EndInterruptedRunsAsync();

            Assert.Empty(store.All());
            Assert.Empty(reporter.Told);
        });
    }

    /// <summary>
    /// A run that fails while its working copy is made has no branch to write down why, so the
    /// store is the only place that sentence is kept. After a restart it has to be the same one
    /// the board showed at the time.
    /// </summary>
    [Fact]
    public async Task EndInterruptedRunsAsync_PrepareFailed_KeepsItsSentence()
    {
        var folder = Directory.CreateTempSubdirectory("kn-coordinator-").FullName;
        var database = Path.Combine(folder, "runs.db");

        try
        {
            // The real provider, whose own name check refuses the repository before git is run,
            // so the sentence under test is one the tool actually writes.
            var provider = new WorkspaceProvider(
                new GitRunner(new ProcessRunner(), NullLogger<GitRunner>.Instance),
                Options.Create(new WorkspaceOptions { Root = Path.Combine(folder, "workspaces") }),
                NullLogger<WorkspaceProvider>.Instance);

            var first = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance);

            Run failed;

            using (var coordinator = NewCoordinator(first, workspaces: provider))
            {
                var started = await coordinator.StartAsync(Request() with { Repository = "not-a-repository" });

                failed = await WaitUntil(first, started.Id, run => run.State == RunState.Failed);
            }

            // Read from the run rather than typed here, or this would test the provider's wording
            // instead of what survives.
            var sentence = Step(failed, "Prepare").Detail;

            Assert.Equal(RunStepState.Failed, State(failed, "Prepare"));
            Assert.False(string.IsNullOrWhiteSpace(sentence));

            // A second store and coordinator on the same file is what the tool looks like after a
            // restart, and the startup visit is the first thing it does.
            var second = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance);

            using var after = NewCoordinator(second);

            await after.EndInterruptedRunsAsync();

            var kept = after.Find(failed.Id)!;

            Assert.Equal(RunStepState.Failed, State(kept, "Prepare"));
            Assert.Equal(sentence, Step(kept, "Prepare").Detail);

            foreach (var step in kept.Steps.SkipWhile(step => step.Name != "Prepare").Skip(1))
            {
                Assert.Equal(RunStepState.Waiting, step.State);
            }

            // The startup visit only ends steps still running, so it left this run as it was.
            Assert.Equal(
                failed.Steps.Select(step => step.State),
                kept.Steps.Select(step => step.State));
        }
        finally
        {
            SqliteConnection.ClearAllPools();

            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_PersonsStepReached_LeavesItWaitingWithNoMove()
    {
        // The tool stopping never moves a person's step: nothing was lost.
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store, workflows: ApproveList());

            var run = NewStoredRun() with
            {
                Steps = Workflow.NewSteps(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land)),
            };

            var stored = StoredRuns.AddWithMoves(
                store, run.Succeeded(0, "Copied.").Succeeded(1, "Wrote a plan.").Waiting(2));

            var before = store.Moves(stored.Id).Count;

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(stored.Id)!;

            Assert.Equal(RunStepState.Waiting, after.Steps[2].State);
            Assert.NotNull(after.Steps[2].StartedAt);
            Assert.Equal(RunState.Idle, after.State);
            Assert.Equal(before, store.Moves(stored.Id).Count);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_StoppedBetweenTwoSteps_LeavesTheRunAsItWas()
    {
        // C4: no running step and an unreached current step. Ending it here is not safe yet, so it
        // stays as it was (STEP_MOVES_SPEC.md §4).
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var stored = StoredRuns.AddWithMoves(
                store, NewStoredRun().Succeeded(0, "Copied.").Succeeded(1, "Wrote a plan."));

            var moves = store.Moves(stored.Id).Count;

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(stored.Id)!;

            Assert.Equal(stored.Steps, after.Steps);
            Assert.Equal(RunState.Idle, after.State);
            Assert.Null(after.Steps[2].StartedAt);
            Assert.Equal(moves, store.Moves(stored.Id).Count);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_PausedRun_LeavesItPausedAndStartsNothing()
    {
        // A paused run rests on purpose, so a restart must not read it as cut off or start anything
        // from it.
        await WithFreshStore(async store =>
        {
            string id;

            using (var before = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource()))
            {
                id = (await PausedAtADecide(before, store)).Id;

                await WaitUntilNoneWorking(before);
            }

            var movesBefore = store.Moves(id).Count;

            // A second coordinator on the same store is what the tool looks like after a restart.
            var reporter = new PretendReporter();
            var steps = new PretendSteps(PretendSteps.Fine);

            using var after = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), reporter);

            await after.EndInterruptedRunsAsync();

            var kept = store.Find(id)!;

            Assert.Equal(RunState.Paused, kept.State);
            Assert.Equal(RunStepState.Paused, kept.Steps.Single(step => step.State == RunStepState.Paused).State);
            Assert.DoesNotContain(store.Moves(id), move => move.Event == StepEvent.Interrupt);
            Assert.Equal(movesBefore, store.Moves(id).Count);
            Assert.Empty(steps.Ran);
            Assert.Empty(reporter.Told);
            Assert.Equal(0, after.Queue().Working);

            await Cleared(after, id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_QueuedRunWithRoom_StartsIt()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");
            var events = new PretendEventHub();

            var queued = store.Add(NewStoredRun(), start: false);

            using var coordinator = Limited(store, steps, Limit(5), events: events);

            await coordinator.EndInterruptedRunsAsync();
            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(RunState.Working, store.Find(queued.Id)!.State);

            // A closed transcript drops every later event, so closing this one would leave the run's
            // transcript empty for the whole of its life.
            Assert.DoesNotContain(queued.Id, events.Closed);

            steps.Release();
            await EndedAndDiscarded(coordinator, store, queued.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_Always_SweepsAllButTheStoredFolders()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new SweepingWorkspaces();
            var owned = Path.Combine(Path.GetTempPath(), "kn-owned-folder");

            StoredRuns.AddWithMoves(store, FinishedRun() with { Id = "aaaaaaaa", Directory = owned });
            StoredRuns.AddWithMoves(store, FinishedRun() with { Id = "bbbbbbbb", Directory = null });

            using var coordinator = NewCoordinator(store, workspaces: workspaces);

            workspaces.Release();
            await coordinator.EndInterruptedRunsAsync();

            Assert.Equal(new[] { owned }, workspaces.Owned!);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_QueuedRunWithRoom_SweepsBeforeStartingIt()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new SweepingWorkspaces();
            var queued = store.Add(NewStoredRun(), start: false);

            using var coordinator = NewCoordinator(store, workspaces: workspaces);

            // A queued run records its folder only once Prepare finishes, so a sweep that ran after
            // it started could delete the folder it is making.
            var visit = coordinator.EndInterruptedRunsAsync();
            await workspaces.Sweeping.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Empty(store.Moves(queued.Id));

            workspaces.Release();
            await visit;

            Assert.NotEmpty(store.Moves(queued.Id));

            await EndedAndDiscarded(coordinator, store, queued.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_SweepThrows_StillStartsQueuedRuns()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new SweepingWorkspaces(fails: true);
            var queued = store.Add(NewStoredRun(), start: false);

            using var coordinator = NewCoordinator(store, workspaces: workspaces);

            workspaces.Release();
            await coordinator.EndInterruptedRunsAsync();

            Assert.NotEmpty(store.Moves(queued.Id));

            await EndedAndDiscarded(coordinator, store, queued.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_QueuedRunAndHeldQueue_LeavesItQueued()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();

            HoldingRun(store, "bbbbbbbb");

            var queued = store.Add(NewStoredRun("aaaaaaaa"), start: false);

            using var coordinator = NewCoordinator(store, events: events);

            await coordinator.EndInterruptedRunsAsync();

            // Starting a waiting run makes its first move before the visit returns, so a run that was
            // wrongly started would already show it.
            Assert.Equal(RunState.Queued, store.Find(queued.Id)!.State);
            Assert.Empty(store.Moves(queued.Id));
            Assert.DoesNotContain(queued.Id, events.Closed);
        });
    }
}
