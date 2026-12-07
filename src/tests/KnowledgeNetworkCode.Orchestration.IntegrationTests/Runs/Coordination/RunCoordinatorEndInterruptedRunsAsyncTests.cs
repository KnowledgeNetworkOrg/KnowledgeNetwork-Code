using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorEndInterruptedRunsAsyncTests : RunCoordinatorTestsBase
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithReporter(reporter)
                .Build();

            var run = RunBuilder.Usual().Build()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Starting(1);

            StoredRuns.AddWithMoves(store, run);

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(run.Id)!;

            // C2: found at the next start.
            after.State.ShouldBe(RunState.Interrupted);
            State(after, "Prepare").ShouldBe(RunStepState.Succeeded);
            State(after, "Plan").ShouldBe(RunStepState.Interrupted);
            Step(after, "Plan").Detail.ShouldBe("The tool was stopped before this step finished.");
            Tuples(store.Moves(run.Id))[^1].ShouldBe((1, RunStepState.Running, StepEvent.Interrupt, RunStepState.Interrupted));

            // The steps after it stay waiting, with no move; the page draws a waiting step of an
            // ended run as skipped, so a step nobody will now reach does not look like it is coming.
            State(after, "Edit").ShouldBe(RunStepState.Waiting);
            State(after, "Check").ShouldBe(RunStepState.Waiting);
            State(after, "Land").ShouldBe(RunStepState.Waiting);

            // Moving a card because a machine had a bad minute is worse than leaving it where its
            // owner put it, so the board is never told about this.
            reporter.Told.ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_FinishedRun_LeavesItUnchanged()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithReporter(reporter)
                .Build();

            var finished = RunBuilder.Usual().Build()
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

            after.State.ShouldBe(RunState.Finished);
            after.PullRequestNumber.ShouldBe(50);
            after.PullRequestUrl.ShouldBe("https://github.com/someone/some-repo/pull/50");

            foreach (var step in after.Steps)
            {
                step.State.ShouldBe(RunStepState.Succeeded);
            }

            reporter.Told.ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_Always_ClosesEveryTranscript()
    {
        await WithFreshStore(async store =>
        {
            var hub = new PretendEventHub();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithEvents(hub)
                .Build();

            var running = RunBuilder.Usual().Identified("aaaaaaaa").Build().Succeeded(0, "Copied the repository and cut a branch.").Starting(1);
            var finished = RunBuilder.Usual().Identified("bbbbbbbb").Build()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .Succeeded(3, "Reviewed the change: PASS.")
                .Succeeded(4, "The checks passed.")
                .Succeeded(5, "Pushed the branch and opened pull request #50.");

            StoredRuns.AddWithMoves(store, running);
            StoredRuns.AddWithMoves(store, finished);

            await coordinator.EndInterruptedRunsAsync();

            hub.Closed.ShouldContain(running.Id);
            hub.Closed.ShouldContain(finished.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_EmptyStore_DoesNothing()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithReporter(reporter)
                .Build();

            await coordinator.EndInterruptedRunsAsync();

            store.All().ShouldBeEmpty();
            reporter.Told.ShouldBeEmpty();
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
        var folder = new TempFolder("kn-coordinator-");
        var database = Path.Combine(folder.Path, "runs.db");

        try
        {
            // The real provider, whose own name check refuses the repository before git is run,
            // so the sentence under test is one the tool actually writes.
            var provider = new WorkspaceProvider(
                RealGitRunnerBuilder.Build(),
                Options.Create(new WorkspaceOptions { Root = Path.Combine(folder.Path, "workspaces") }),
                NullLogger<WorkspaceProvider>.Instance);

            var first = new WatchedRunStore(
                new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance, TimeProvider.System));

            Run failed;

            using (var coordinator = new RunCoordinatorBuilder(first)
                .WithWorkspaces(provider)
                .Build())
            {
                var started = await coordinator.StartAsync(Request() with { Repository = "not-a-repository" });

                failed = await WaitForEnd(first, started.Id);
            }

            // Read from the run rather than typed here, or this would test the provider's wording
            // instead of what survives.
            var sentence = Step(failed, "Prepare").Detail;

            State(failed, "Prepare").ShouldBe(RunStepState.Failed);
            string.IsNullOrWhiteSpace(sentence).ShouldBeFalse();

            // A second store and coordinator on the same file is what the tool looks like after a
            // restart, and the startup visit is the first thing it does.
            var second = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance, TimeProvider.System);

            using var after = new RunCoordinatorBuilder(second)
                .Build();

            await after.EndInterruptedRunsAsync();
            await Rested(after.AllWorkUnderWay());

            var kept = after.Find(failed.Id)!;

            State(kept, "Prepare").ShouldBe(RunStepState.Failed);
            Step(kept, "Prepare").Detail.ShouldBe(sentence);

            foreach (var step in kept.Steps.SkipWhile(step => step.Name != "Prepare").Skip(1))
            {
                step.State.ShouldBe(RunStepState.Waiting);
            }

            // The startup visit only ends steps still running, so it left this run as it was.
            kept.Steps.Select(step => step.State).ShouldBe(failed.Steps.Select(step => step.State));
        }
        finally
        {
            SqliteFiles.LetGoOfDatabasesIn(folder.Path);

            folder.Dispose();
        }
    }

    /// <summary>
    /// The tool stopping never moves a person's step: nothing was lost. A gate already reached stays
    /// as it is; one the run stopped before is marked reached, as walking to it would have, so it can
    /// be answered (#190, C3; #194). Either way no move is made.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EndInterruptedRunsAsync_PersonsStep_IsLeftWaitingAndReachedWithNoMove(bool alreadyReached)
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkflows(ApproveList())
                .Build();

            var run = RunBuilder.Usual().Build() with
            {
                Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land)),
            };

            var reached = run.Succeeded(0, "Copied.").Succeeded(1, "Wrote a plan.");
            var stored = StoredRuns.AddWithMoves(
                store,
                alreadyReached
                    ? reached.Waiting(2, new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero))
                    : reached);

            var before = store.Moves(stored.Id).Count;
            var startedBefore = store.Find(stored.Id)!.Steps[2].StartedAt;

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(stored.Id)!;

            after.Steps[2].State.ShouldBe(RunStepState.Waiting);
            after.Steps[2].StartedAt.ShouldNotBeNull();
            after.State.ShouldBe(RunState.Idle);
            store.Moves(stored.Id).Count.ShouldBe(before);

            if (alreadyReached)
            {
                after.Steps[2].StartedAt.ShouldBe(startedBefore);
            }
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_StoppedBetweenTwoSteps_InterruptsTheNextStep()
    {
        // C4: no running step and an unreached next step. The run is ended at that step as
        // interrupted, so the person can resume it rather than find it stuck (STEP_MOVES_SPEC.md
        // §4, C4; #194).
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithReporter(reporter)
                .Build();

            var stored = StoredRuns.AddWithMoves(
                store, RunBuilder.Usual().Build().Succeeded(0, "Copied.").Succeeded(1, "Wrote a plan."));

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(stored.Id)!;

            after.State.ShouldBe(RunState.Interrupted);
            after.Steps[2].State.ShouldBe(RunStepState.Interrupted);
            after.Steps[2].Detail.ShouldBe("The tool stopped before this step began.");
            after.Steps[2].StartedAt.ShouldBeNull();

            var move = store.Moves(stored.Id)[^1];

            (move.PositionWhenWritten, move.FromState, move.Event, move.ToState).ShouldBe((2, RunStepState.Waiting, StepEvent.Interrupt, RunStepState.Interrupted));

            // The steps after it stay waiting; the board is never told.
            after.Steps[3].State.ShouldBe(RunStepState.Waiting);
            after.Steps[4].State.ShouldBe(RunStepState.Waiting);
            after.Steps[5].State.ShouldBe(RunStepState.Waiting);
            reporter.Told.ShouldBeEmpty();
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

            using (var before = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .Build())
            {
                id = (await PausedAtADecide(before, store)).Id;

                await WaitUntilNoPassUnderWay(before);
            }

            var movesBefore = store.Moves(id).Count;

            // A second coordinator on the same store is what the tool looks like after a restart.
            var reporter = new PretendReporter();
            var steps = new PretendSteps(PretendSteps.Fine);
            var pullRequests = new PretendPullRequests();

            using var after = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .Build();

            await after.EndInterruptedRunsAsync();
            await Rested(after.AllWorkUnderWay());

            var kept = store.Find(id)!;

            kept.State.ShouldBe(RunState.Paused);
            kept.Steps.Single(step => step.State == RunStepState.Paused).State.ShouldBe(RunStepState.Paused);
            store.Moves(id).ShouldNotContain(move => move.Event == StepEvent.Interrupt);
            store.Moves(id).Count.ShouldBe(movesBefore);
            steps.Ran.ShouldBeEmpty();
            reporter.Told.ShouldBeEmpty();

            // It holds a draft, so a restart that rebuilt every run would have asked GitHub for it.
            kept.PullRequestNumber.ShouldNotBeNull();
            pullRequests.Calls.ShouldBeEmpty();

            // The paused run still holds its place after the restart.
            after.Queue().Working.ShouldBe(1);

            await Cleared(after, id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_RunWaitingForAPersonAndAQueuedRun_LeavesItQueued()
    {
        // A run waiting for a person still holds its place after a restart, so the queued run keeps
        // waiting rather than starting (#505).
        await WithFreshStore(async store =>
        {
            var run = RunBuilder.Usual().Build() with
            {
                Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land)),
            };

            var waiting = StoredRuns.AddWithMoves(
                store, run.Succeeded(0, "Copied.").Succeeded(1, "Wrote a plan.").Waiting(2, DateTimeOffset.UtcNow));

            var queued = store.Add(RunBuilder.Usual().Identified("bbbbbbbb").Build(), start: false);

            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Limit(1))
                .Build();

            await coordinator.EndInterruptedRunsAsync();

            store.Find(waiting.Id)!.State.ShouldBe(RunState.Idle);
            store.Find(queued.Id)!.State.ShouldBe(RunState.Queued);
            store.Moves(queued.Id).ShouldBeEmpty();
            steps.Ran.ShouldBeEmpty();
            coordinator.Queue().Working.ShouldBe(1);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_QueuedRunWithRoom_StartsIt()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Plan");
            var events = new PretendEventHub();

            var queued = store.Add(RunBuilder.Usual().Build(), start: false);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithRunOptions(Limit(5))
                .WithEvents(events)
                .Build();

            await coordinator.EndInterruptedRunsAsync();
            await steps.Holding.WaitAsync(TestWaits.StuckAfter);

            store.Find(queued.Id)!.State.ShouldBe(RunState.Working);

            // A closed transcript drops every later event, so closing this one would leave the run's
            // transcript empty for the whole of its life.
            events.Closed.ShouldNotContain(queued.Id);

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .Build();

            workspaces.Release();
            await coordinator.EndInterruptedRunsAsync();

            (workspaces.Owned!).ShouldBe(new[] { owned });
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_QueuedRunWithRoom_SweepsBeforeStartingIt()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new SweepingWorkspaces();
            var queued = store.Add(RunBuilder.Usual().Build(), start: false);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .Build();

            // A queued run records its folder only once Prepare finishes, so a sweep that ran after
            // it started could delete the folder it is making.
            var visit = coordinator.EndInterruptedRunsAsync();
            await workspaces.Sweeping.WaitAsync(TestWaits.StuckAfter);

            store.Moves(queued.Id).ShouldBeEmpty();

            workspaces.Release();
            await visit;

            store.Moves(queued.Id).ShouldNotBeEmpty();

            await EndedAndDiscarded(coordinator, store, queued.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_SweepThrows_StillStartsQueuedRuns()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new SweepingWorkspaces(fails: true);
            var queued = store.Add(RunBuilder.Usual().Build(), start: false);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .Build();

            workspaces.Release();
            await coordinator.EndInterruptedRunsAsync();

            store.Moves(queued.Id).ShouldNotBeEmpty();

            await EndedAndDiscarded(coordinator, store, queued.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_SweepPastTheLimit_GoesOn()
    {
        // A sweep that never returns is stopped after its limit, and the visit still offers the
        // queue rather than holding the tool's start open.
        await WithFreshStore(async store =>
        {
            var clock = new FakeTimeProvider();
            var sweep = new TokenWaitingSweep();

            var queued = store.Add(RunBuilder.Usual().Build(), start: false);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(sweep)
                .WithTime(clock)
                .Build();

            var visit = coordinator.EndInterruptedRunsAsync();

            await sweep.Started.WaitAsync(TestWaits.StuckAfter);

            clock.Advance(TimeSpan.FromMinutes(9));

            sweep.Token.IsCancellationRequested.ShouldBeFalse("the sweep should still have a minute left");

            clock.Advance(TimeSpan.FromMinutes(2));

            sweep.Token.IsCancellationRequested.ShouldBeTrue("the sweep should be stopped at its limit");

            // The ceiling makes a lost limit fail the test rather than hang the suite.
            await visit.WaitAsync(TestWaits.StuckAfter);

            store.Moves(queued.Id).ShouldNotBeEmpty();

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

            var queued = store.Add(RunBuilder.Usual().Identified("aaaaaaaa").Build(), start: false);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithEvents(events)
                .Build();

            await coordinator.EndInterruptedRunsAsync();

            // Starting a waiting run makes its first move before the visit returns, so a run that was
            // wrongly started would already show it.
            store.Find(queued.Id)!.State.ShouldBe(RunState.Queued);
            store.Moves(queued.Id).ShouldBeEmpty();
            events.Closed.ShouldNotContain(queued.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_StoppedBeforeLand_InterruptsItAndRetryRunsTheTrialAgain()
    {
        // A run stopped between its last step and Land is ended at Land, which never started; a
        // retry sends it back to waiting, so the trial runs again rather than publishing unchecked
        // (STEP_MOVES_SPEC.md §4, C4; #167, #194).
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge(["README.md"], []);
            using var folder = new TempFolder("kn-coordinator-");
            File.WriteAllText(Path.Combine(folder.Path, ".git"), "gitdir: pretend");

            var run = RunBuilder.Usual().Build()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .Succeeded(3, "Reviewed the change: PASS.")
                .Succeeded(4, "The checks passed.") with
            {
                Directory = folder.Path,
                Branch = "run/31-the-agent-steps-aaaaaaaa",
                BaseBranch = "main",
                BaseCommit = PretendCommits.Head,
            };

            StoredRuns.AddWithMoves(store, run);

            using (var visiting = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithBaseMerge(baseMerge)
                .Build())
            {
                await visiting.EndInterruptedRunsAsync();
            }

            var interrupted = store.Find(run.Id)!;

            interrupted.State.ShouldBe(RunState.Interrupted);
            interrupted.Steps[^1].State.ShouldBe(RunStepState.Interrupted);
            interrupted.Steps[^1].Detail.ShouldBe("The tool stopped before this step began.");
            interrupted.Steps[^1].StartedAt.ShouldBeNull();
            baseMerge.Trials.ShouldBe(0);
            landing.WasAsked.ShouldBeFalse();

            using var after = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLanding(landing)
                .WithBaseMerge(baseMerge)
                .Build();

            (await after.RetryAsync(run.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, run.Id);

            finished.State.ShouldBe(RunState.Finished);
            (baseMerge.Trials >= 2).ShouldBeTrue();
            landing.WasAsked.ShouldBeTrue();

            await Cleared(after, run.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_RefusedStart_InterruptsTheWaitingStep()
    {
        // A Start the store refused leaves the step Waiting and unreached with nothing running, the
        // same shape a stop between two steps leaves; the visit ends it (#194; the 2026-09-27 note).
        await WithFreshStore(async store =>
        {
            using (var first = new RunCoordinatorBuilder(new RefusingStore(store, 1, StepEvent.Start))
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .Build())
            {
                var started = await first.StartAsync(Request());

                await WaitUntil(
                    store,
                    started.Id,
                    current => current.Steps[0].State == RunStepState.Succeeded
                        && current.Steps[1].State == RunStepState.Waiting);

                await Rested(first.AllWorkUnderWay());
            }

            var id = store.All().ShouldHaveSingleItem().Id;

            using var visiting = new RunCoordinatorBuilder(store)
                .Build();

            await visiting.EndInterruptedRunsAsync();

            var after = store.Find(id)!;

            after.State.ShouldBe(RunState.Interrupted);
            after.Steps[1].State.ShouldBe(RunStepState.Interrupted);
            after.Steps[1].Detail.ShouldBe("The tool stopped before this step began.");
            after.Steps[1].StartedAt.ShouldBeNull();
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_RunHoldingADraft_LeavesItOpenAndRebuildsItAsInterrupted()
    {
        // The visit never closes a draft or tells the board, but a tool that stopped wrote nothing
        // to GitHub, so the description is rebuilt in the background to say interrupted.
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var run = RunBuilder.Usual()
                .InDirectory("C:\\does-not-exist")
                .OnBranch("run/31-the-agent-steps-0badcafe")
                .CutFrom("main", "basecafe0")
                .Build() with
            {
                PullRequestNumber = 50,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
            };

            var stored = StoredRuns.AddWithMoves(
                store, run.Succeeded(0, "Copied.").Succeeded(1, "Wrote a plan.").Starting(2));

            await coordinator.EndInterruptedRunsAsync();
            await Rested(coordinator.AllWorkUnderWay());

            var after = store.Find(stored.Id)!;

            after.PullRequestNumber.ShouldBe(50);
            after.PullRequestUrl.ShouldBe("https://github.com/someone/some-repo/pull/50");
            pullRequests.Closed.ShouldBeNull();
            pullRequests.Updated.ShouldHaveSingleItem();
            RunBlockReader.Read(pullRequests.Updated[0].Body)!.State.ShouldBe("interrupted");
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_GitHubSlow_ReturnsBeforeTheRebuildEnds()
    {
        await WithFreshStore(async store =>
        {
            var updating = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource();

            var pullRequests = new PretendPullRequests
            {
                WhenUpdated = () =>
                {
                    updating.TrySetResult();

                    return release.Task;
                },
            };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var run = RunBuilder.Usual()
                .InDirectory("C:\\does-not-exist")
                .OnBranch("run/31-the-agent-steps-0badcafe")
                .CutFrom("main", "basecafe0")
                .Build() with
            {
                PullRequestNumber = 50,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
            };

            StoredRuns.AddWithMoves(
                store, run.Succeeded(0, "Copied.").Succeeded(1, "Wrote a plan.").Starting(2));

            await coordinator.EndInterruptedRunsAsync();
            await updating.Task.WaitAsync(TestWaits.StuckAfter);

            // The rebuild is still held, so the start did not wait for it.
            coordinator.AllWorkUnderWay().IsCompleted.ShouldBeFalse();

            release.SetResult();
            await Rested(coordinator.AllWorkUnderWay());
            pullRequests.Updated.ShouldHaveSingleItem();
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_StoppedBeforeALoopsDecide_MarksItReachedAndItCanBeAnswered()
    {
        // A loop's Decide is written with the Check that asked for it, and marked reached only once
        // the draft shows why. A stop between the two leaves it unreached; the visit marks it
        // reached without opening or updating a draft, and the person can answer it (#194).
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var reporter = new PretendReporter();
            var steps = new PretendSteps(PretendSteps.Fine);

            var kinds = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land));

            RunStep decide = new()
            {
                Name = "Decide",
                Kind = RunStepKind.Approve,
                Performer = RunPerformer.Person,
                Stage = kinds[3].Stage,
                Detail = "The check was blocked: the build needs a secret.",
                Origin = RunStepOrigin.ReviewLoop,
                BlockPart = RunStepBlockPart.Tests,
                Round = 0,
            };

            var run = (RunBuilder.Usual().Build() with
                {
                    Steps = [.. kinds.Take(4), decide, kinds[4]],
                    PullRequestNumber = 50,
                    PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
                })
                .Succeeded(0, "Copied.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .FixRequested(3, "Blocked.");

            var stored = StoredRuns.AddWithMoves(store, run);
            var moves = store.Moves(stored.Id).Count;

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .Build();

            await coordinator.EndInterruptedRunsAsync();
            await Rested(coordinator.AllWorkUnderWay());

            var reached = store.Find(stored.Id)!;

            reached.State.ShouldBe(RunState.Idle);
            reached.Steps[4].State.ShouldBe(RunStepState.Waiting);
            reached.Steps[4].StartedAt.ShouldNotBeNull();
            store.Moves(stored.Id).Count.ShouldBe(moves);
            pullRequests.Calls.ShouldBeEmpty();
            steps.Ran.ShouldBeEmpty();
            reporter.Told.ShouldBeEmpty();

            var answer = await coordinator.AnswerAsync(stored.Id, "", DecideAnswer.ContinueWithoutResolution);

            answer.ShouldNotBeNull();
            answer.Succeeded.ShouldBeTrue(answer.Detail);
            store.Moves(stored.Id).ShouldContain(move => move.PositionWhenWritten == 4 && move.Event == StepEvent.ContinueWithoutResolution);

            await WaitForEnd(store, stored.Id);
            await Cleared(coordinator, stored.Id);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_RunTwice_ChangesNothingTheSecondTimeAndStartsNoStep()
    {
        // The visit runs at every start. A second visit finds every run already ended or reached,
        // so it moves nothing and starts no agent (#194).
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);

            var between = StoredRuns.AddWithMoves(
                store, RunBuilder.Usual().Identified("aaaaaaaa").Build().Succeeded(0, "Copied.").Succeeded(1, "Wrote a plan."));
            var running = StoredRuns.AddWithMoves(
                store, RunBuilder.Usual().Identified("bbbbbbbb").Build().Succeeded(0, "Copied.").Starting(1));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            await coordinator.EndInterruptedRunsAsync();

            var first = (store.Find(between.Id)!, store.Find(running.Id)!);
            var moves = (store.Moves(between.Id).Count, store.Moves(running.Id).Count);

            await coordinator.EndInterruptedRunsAsync();

            (store.Moves(between.Id).Count, store.Moves(running.Id).Count).ShouldBe(moves);
            store.Find(between.Id)!.Steps.Select(step => (step.State, step.Detail)).ShouldBe(first.Item1.Steps.Select(step => (step.State, step.Detail)));
            store.Find(running.Id)!.Steps.Select(step => (step.State, step.Detail)).ShouldBe(first.Item2.Steps.Select(step => (step.State, step.Detail)));
            store.Find(between.Id)!.State.ShouldBe(RunState.Interrupted);
            store.Find(running.Id)!.State.ShouldBe(RunState.Interrupted);
            steps.Ran.ShouldBeEmpty();
            coordinator.Queue().Working.ShouldBe(0);
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_UnfinishedJudgeSession_DropsItAndRemovesLeftoverFolders()
    {
        await WithFreshStore(async store =>
        {
            using var folder = new TempFolder("kn-judge-");

            var run = StoredRuns.AddWithMoves(
                store,
                RunBuilder.Usual().JudgedBy("claude").Build()
                    .Succeeded(0, "Copied the repository and cut a branch.")
                    .Succeeded(1, "Wrote a plan.")
                    .Succeeded(2, "Made the change.")
                    .Succeeded(3, "Reviewed the change: PASS.")
                    .Succeeded(4, "The checks passed.")
                    .Succeeded(5, "Pushed the branch and opened pull request #50."));

            store.Begin(new JudgeSessionStart
            {
                RunId = run.Id,
                Moment = JudgeMoment.AfterRound,
                StepId = run.Steps[3].Id,
                StepAttempt = run.Steps[3].Attempt,
                StartedAt = DateTimeOffset.UtcNow,
                Agent = "claude",
            });

            var judgeFolder = Path.Combine(folder.Path, "judge", run.Id, "1");

            Directory.CreateDirectory(judgeFolder);
            File.WriteAllText(Path.Combine(judgeFolder, "card.md"), "The card.");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithJudge(new RemovingJudge(Path.Combine(folder.Path, "judge")))
                .WithJudgeSessions(store)
                .Build();

            await coordinator.EndInterruptedRunsAsync();

            store.Of(run.Id).ShouldHaveSingleItem().Outcome.ShouldBe(JudgeSessionOutcome.Dropped);
            Directory.Exists(judgeFolder).ShouldBeFalse();
        });
    }

    [Fact]
    public async Task EndInterruptedRunsAsync_JudgeThatThrowsWhileRemovingFolders_StillEndsTheRuns()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithJudge(new ThrowingRemover())
                .Build();

            var run = RunBuilder.Usual().Build()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Starting(1);

            StoredRuns.AddWithMoves(store, run);

            await coordinator.EndInterruptedRunsAsync();

            store.Find(run.Id)!.State.ShouldBe(RunState.Interrupted);
        });
    }

    /// <summary>A judge stand-in that fails when it is asked to remove what a stopped tool left.</summary>
    private sealed class ThrowingRemover : IConflictJudge
    {
        public Task<IReadOnlyList<JudgeQuestion>> RunAsync(
            string runId,
            JudgeMoment moment,
            int followedPosition,
            JudgeRound? round,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<JudgeQuestion>>([]);

        public Task<AnswerReading> ReadAnswerAsync(
            string runId,
            int decisionPosition,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(AnswerReading.NotRead);

        public void RemoveLeftoverFolders() => throw new InvalidOperationException("The judge broke.");
    }

    /// <summary>A judge stand-in that removes the folders a stopped tool left.</summary>
    private sealed class RemovingJudge(string folder) : IConflictJudge
    {
        public Task<IReadOnlyList<JudgeQuestion>> RunAsync(
            string runId,
            JudgeMoment moment,
            int followedPosition,
            JudgeRound? round,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<JudgeQuestion>>([]);

        public Task<AnswerReading> ReadAnswerAsync(
            string runId,
            int decisionPosition,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(AnswerReading.NotRead);

        public void RemoveLeftoverFolders()
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
