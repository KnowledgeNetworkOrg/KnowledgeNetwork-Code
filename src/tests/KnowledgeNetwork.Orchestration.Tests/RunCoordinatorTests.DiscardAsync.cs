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
    [Fact]
    public async Task DiscardAsync_FinishedRun_ForgetsEventHub()
    {
        // RunToCompletion always discards the run on its way out, which is what this exercises.
        var hub = new PretendEventHub();

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), events: hub);

        Assert.Contains(run.Id, hub.Forgotten);
    }

    /// <summary>
    /// A restart loses every working-copy handle held in memory, while the folders stay on disk.
    /// Discard has to give those folders back all the same.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AfterRestart_ReleasesStoredWorkingCopy()
    {
        var folder = Directory.CreateTempSubdirectory("kn-coordinator-").FullName;
        var database = Path.Combine(folder, "runs.db");

        try
        {
            var run = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Failed(1, "The plan step failed.")
                with
                {
                    Directory = Path.Combine(folder, "runs", "31-aaaaaaaa"),
                    Branch = "run/31-the-agent-steps-aaaaaaaa",
                    BaseBranch = "main",
                    BaseCommit = PretendCommits.Head,
                };

            var first = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance);

            using (NewCoordinator(first))
            {
                StoredRuns.AddWithMoves(first, run);
            }

            // A second coordinator on the same file is what the tool looks like after a restart:
            // the run is stored, but no handle to its working copy is held anywhere.
            var store = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance);
            var workspaces = new PretendWorkspaces();

            using var after = NewCoordinator(store, workspaces: workspaces);

            Assert.True((await after.DiscardAsync(run.Id))!.Succeeded);

            var released = Assert.Single(workspaces.Released);

            Assert.Equal(run.Directory, released.Directory);
            Assert.Equal(run.Branch, released.Branch);
            Assert.Equal(run.BaseCommit, released.BaseCommit);
            Assert.Null(store.Find(run.Id));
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
    public async Task DiscardAsync_NoWorkingCopy_ReleasesNothing()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new PretendWorkspaces();

            using var coordinator = NewCoordinator(store, workspaces: workspaces);

            var run = NewStoredRun().Failed(0, "The repository could not be copied.");

            StoredRuns.AddWithMoves(store, run);

            Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);

            Assert.Empty(workspaces.Released);
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// The case the card was written for: Discard pressed on a run an agent is still working is
    /// refused and tears nothing out from under it; once cancelled and at rest, it succeeds.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_WorkingAtCheck_RefusesAndKeepsTheRun()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Check");
            var workspaces = new PretendWorkspaces();

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), workspaces,
                new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.DiscardAsync(started.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("has not ended", refused.Detail);

            var running = store.Find(started.Id);

            Assert.NotNull(running);
            Assert.Equal(RunState.Working, running.State);
            Assert.True(Directory.Exists(running.Directory!));
            Assert.Empty(workspaces.Released);
            Assert.True(steps.IsHolding);

            Assert.True((await coordinator.CancelAsync(started.Id))!.Succeeded);

            await WaitUntil(store, started.Id, run => run.State is RunState.Cancelled);

            await Discarded(coordinator, started.Id);

            Assert.Null(store.Find(started.Id));
        });
    }

    /// <summary>A run waiting at a person's step has not ended, so Discard refuses it too.</summary>
    [Fact]
    public async Task DiscardAsync_WaitingAtAPersonsStep_RefusesAndKeepsTheRun()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = Coordinated(
                store, FlaggingOnce(), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            Assert.Equal(RunState.Idle, store.Find(started.Id)!.State);

            var refused = await coordinator.DiscardAsync(started.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("has not ended", refused.Detail);
            Assert.NotNull(store.Find(started.Id));

            await Cleared(coordinator, started.Id);
        });
    }

    /// <summary>
    /// A failure is recorded before its pass has finished, and a Discard then would race the pass's
    /// tail. The rebuild of the draft after the failure is held, because the close comes before the
    /// failure is recorded.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_FailureRecordedButPassUnwinding_RefusesUntilThePassRests()
    {
        await WithFreshStore(async store =>
        {
            var updating = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            var pullRequests = new PretendPullRequests
            {
                WhenUpdated = () =>
                {
                    updating.TrySetResult();

                    return release.Task;
                },
            };

            var steps = new PretendSteps(step => step == "Review"
                ? new AgentStepResult { Succeeded = false, Detail = "The review step failed." }
                : PretendSteps.Fine(step));

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new ListSource(AgentStepRunnerTests.Kinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Edit,
                    RunStepKind.Review,
                    RunStepKind.Land)),
                pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State is RunState.Failed);
            await updating.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.DiscardAsync(started.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("still stopping", refused.Detail);
            Assert.NotNull(store.Find(started.Id));

            release.SetResult();

            await Discarded(coordinator, started.Id);

            Assert.Null(store.Find(started.Id));
        });
    }

    /// <summary>Discarding while an answer is sealed would delete the working copy it writes into.</summary>
    [Fact]
    public async Task DiscardAsync_AnAnswerHoldsTheSlot_Refuses()
    {
        await WithFreshStore(async store =>
        {
            var start = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            using var coordinator = Coordinated(
                store, FlaggingOnce(), new HoldingPersonSteps(start, release.Task), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.Steps.Any(step => step.Name == "Decide"));

            var answering = coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback);

            await start.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.DiscardAsync(started.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("already being answered or cancelled", refused.Detail);

            release.SetResult();

            Assert.True((await answering)!.Succeeded);

            await Cleared(coordinator, started.Id);
        });
    }

    /// <summary>
    /// A cancel commits and pushes what the agent left, so a discard in the middle of it would delete
    /// the working copy under that commit.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_ACancelHoldsTheSlot_Refuses()
    {
        await WithFreshStore(async store =>
        {
            var recording = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            var steps = new HeldSteps("Check")
            {
                WhenRecordingCancel = () =>
                {
                    recording.TrySetResult();

                    return release.Task;
                },
            };

            using var coordinator = Coordinated(
                store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
                new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());

            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            var cancelling = coordinator.CancelAsync(started.Id);

            await recording.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.DiscardAsync(started.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("already being answered or cancelled", refused.Detail);
            Assert.NotNull(store.Find(started.Id));

            release.SetResult();

            Assert.True((await cancelling)!.Succeeded);

            await Discarded(coordinator, started.Id);
        });
    }

    /// <summary>
    /// A discard in the middle of a merge would read the pull request as open and undo the work
    /// being merged.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AMergeHoldsTheSlot_Refuses()
    {
        await WithFreshStore(async store =>
        {
            var merging = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            var pullRequests = new PretendPullRequests
            {
                WhenMerging = () =>
                {
                    merging.TrySetResult();

                    return release.Task;
                },
            };

            var branches = new PretendBranches();

            using var coordinator = NewCoordinator(store, pullRequests: pullRequests, branches: branches);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var merge = coordinator.MergeAsync(run.Id);

            await merging.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.DiscardAsync(run.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);

            release.SetResult();

            Assert.True((await merge)!.Succeeded);
            Assert.Null(pullRequests.Closed);
            Assert.Empty(branches.Deleted);
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// Undoing a run takes several GitHub calls, and the tool stopping cuts them short. Forgetting
    /// the run then would leave its draft open with no row to discard it from again.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_ToolStopsDuringTheUndo_KeepsTheRun()
    {
        await WithFreshStore(async store =>
        {
            var asked = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            var pullRequests = new PretendPullRequests
            {
                WhenStateAsked = () =>
                {
                    asked.TrySetResult();

                    return release.Task;
                },
            };

            var workspaces = new PretendWorkspaces();

            using var coordinator = NewCoordinator(store, workspaces: workspaces, pullRequests: pullRequests);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var discarding = coordinator.DiscardAsync(run.Id);

            await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));

            coordinator.Dispose();
            release.SetResult();

            var refused = await discarding;

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("stopping", refused.Detail);
            Assert.NotNull(store.Find(run.Id));
            Assert.Empty(workspaces.Released);
        });
    }

    /// <summary>
    /// A finished run with an open pull request: Discard closes it, never merges it, deletes its
    /// branch, puts the card back, and forgets the run.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_FinishedRunWithAnOpenPullRequest_ClosesDeletesMovesAndForgets()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();

            using var coordinator = NewCoordinator(
                store, pullRequests: pullRequests, branches: branches, board: board);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.DiscardAsync(run.Id);

            Assert.True(result!.Succeeded);
            Assert.Equal(["state", "close"], pullRequests.Calls);
            Assert.Equal(("someone/some-repo", 50), pullRequests.Closed);
            Assert.Equal(("someone/some-repo", run.Branch!), Assert.Single(branches.Deleted));
            Assert.Equal(("PVTI_abc123", "In progress"), Assert.Single(board.Moves));
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// A draft already closed, which most failed or cancelled runs leave, is not closed again, and
    /// its branch and card are still undone.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_PullRequestAlreadyClosed_DeletesAndMovesWithoutClosing()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { State = PullRequestState.Closed };
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();

            using var coordinator = NewCoordinator(
                store, pullRequests: pullRequests, branches: branches, board: board);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);

            Assert.Equal(["state"], pullRequests.Calls);
            Assert.Single(branches.Deleted);
            Assert.Single(board.Moves);
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// A failed run that never opened a pull request still has a branch to delete, and GitHub is
    /// never asked about a pull request.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_FailedRunWithNoPullRequest_DeletesTheBranchAndAsksNoPullRequest()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var branches = new PretendBranches();

            using var coordinator = NewCoordinator(
                store, pullRequests: pullRequests, branches: branches);

            var run = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Failed(1, "The plan step failed.")
                with
                {
                    Branch = "run/31-the-agent-steps-aaaaaaaa",
                    Directory = Path.Combine(Path.GetTempPath(), "kn-discard-failed"),
                    BaseBranch = "main",
                    BaseCommit = PretendCommits.Head,
                };

            StoredRuns.AddWithMoves(store, run);

            Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);

            Assert.Empty(pullRequests.Calls);
            Assert.Equal(("someone/some-repo", run.Branch), Assert.Single(branches.Deleted));
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// A pull request already merged is the one exception: nothing is closed or deleted, the card
    /// stays put, and only the run is forgotten.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_MergedPullRequest_TouchesNothingPublishedAndStillForgets()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { State = PullRequestState.Merged };
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();
            var workspaces = new PretendWorkspaces();

            using var coordinator = NewCoordinator(
                store, workspaces: workspaces, pullRequests: pullRequests, branches: branches, board: board);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);

            Assert.Equal(["state"], pullRequests.Calls);
            Assert.Empty(branches.Deleted);
            Assert.Empty(board.Moves);
            Assert.Null(store.Find(run.Id));
            Assert.Single(workspaces.Released);
        });
    }

    /// <summary>
    /// Unread, a merged pull request cannot be told from an open one, so nothing is undone, and the
    /// run is still forgotten.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_StateUnreadable_UndoesNothingAndStillForgets()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { RefuseState = "GitHub could not be reached." };
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();
            var workspaces = new PretendWorkspaces();

            using var coordinator = NewCoordinator(
                store, workspaces: workspaces, pullRequests: pullRequests, branches: branches, board: board);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);

            Assert.Null(pullRequests.Closed);
            Assert.Empty(branches.Deleted);
            Assert.Empty(board.Moves);
            Assert.Null(store.Find(run.Id));
            Assert.Single(workspaces.Released);
        });
    }

    /// <summary>
    /// Discarding one run of a card while another is under way leaves the card where it is: moving
    /// it back would make a card that is being worked look ready to start.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AnotherRunOfTheCardUnderWay_LeavesTheCard()
    {
        await WithFreshStore(async store =>
        {
            var board = new PretendBoardWriter();

            using var coordinator = NewCoordinator(store, board: board);

            var ended = FinishedRunWithCard("aaaaaa01");
            var underWay = NewStoredRun("aaaaaa02").Succeeded(0, "Copied the repository and cut a branch.") with
            {
                ItemId = ended.ItemId,
                StartedFromStatus = ended.StartedFromStatus,
            };

            StoredRuns.AddWithMoves(store, ended);
            StoredRuns.AddWithMoves(store, underWay);

            Assert.False(store.Find(underWay.Id)!.State.IsEnded());
            Assert.True((await coordinator.DiscardAsync(ended.Id))!.Succeeded);
            Assert.Empty(board.Moves);
        });
    }

    /// <summary>
    /// Another run of the card that has ended does not hold it: it may never move the card itself,
    /// being merged or stored before columns were, and two discarded at once must not each wait on
    /// the other.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AnotherRunOfTheCardEnded_StillMovesTheCard()
    {
        await WithFreshStore(async store =>
        {
            var board = new PretendBoardWriter();

            using var coordinator = NewCoordinator(store, board: board);

            var first = FinishedRunWithCard("aaaaaa01");
            var second = FinishedRunWithCard("aaaaaa02");

            StoredRuns.AddWithMoves(store, first);
            StoredRuns.AddWithMoves(store, second);

            Assert.True((await coordinator.DiscardAsync(first.Id))!.Succeeded);
            Assert.Equal(("PVTI_abc123", "In progress"), Assert.Single(board.Moves));
        });
    }

    /// <summary>
    /// A run stored before the column was recorded has nowhere to go back to, and a run started off
    /// the board has no card, so neither asks the board to move anything.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_NoCardOrNoStartingColumn_NeverMovesTheBoard()
    {
        await WithFreshStore(async store =>
        {
            var board = new PretendBoardWriter();

            using var coordinator = NewCoordinator(store, board: board);

            var noColumn = FinishedRunWithCard("aaaaaa01") with { StartedFromStatus = null };
            var noCard = FinishedRunWithCard("aaaaaa02") with { ItemId = null };

            StoredRuns.AddWithMoves(store, noColumn);
            StoredRuns.AddWithMoves(store, noCard);

            Assert.True((await coordinator.DiscardAsync(noColumn.Id))!.Succeeded);
            Assert.True((await coordinator.DiscardAsync(noCard.Id))!.Succeeded);

            Assert.Empty(board.Moves);
        });
    }

    /// <summary>
    /// A run that cannot be cleared from the board is worse than a branch left behind, so a close,
    /// branch deletion or card move that throws lets the steps after it run, and the run still goes.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AStandInThrows_CarriesOnAndForgets()
    {
        await WithFreshStore(async store =>
        {
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();

            using (var coordinator = NewCoordinator(
                store, pullRequests: new PretendPullRequests { RefuseClose = "GitHub said no." }, branches: branches, board: board))
            {
                var run = FinishedRunWithCard("aaaaaa01");

                StoredRuns.AddWithMoves(store, run);

                Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);
                Assert.Single(branches.Deleted);
                Assert.Single(board.Moves);
                Assert.Null(store.Find(run.Id));
            }

            board = new PretendBoardWriter();

            using (var coordinator = NewCoordinator(store, branches: new PretendBranches("GitHub said no."), board: board))
            {
                var run = FinishedRunWithCard("aaaaaa02");

                StoredRuns.AddWithMoves(store, run);

                Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);
                Assert.Single(board.Moves);
                Assert.Null(store.Find(run.Id));
            }

            var workspaces = new PretendWorkspaces();

            using (var coordinator = NewCoordinator(
                store, workspaces: workspaces, board: new PretendBoardWriter(refuse: "GitHub said no.")))
            {
                var run = FinishedRunWithCard("aaaaaa03");

                StoredRuns.AddWithMoves(store, run);

                Assert.True((await coordinator.DiscardAsync(run.Id))!.Succeeded);
                Assert.Single(workspaces.Released);
                Assert.Null(store.Find(run.Id));
            }
        });
    }

    [Fact]
    public async Task DiscardAsync_RunHoldingTheQueue_StartsTheQueuedRun()
    {
        await WithFreshStore(async store =>
        {
            var holder = HoldingRun(store);

            using var coordinator = Limited(store, new PretendSteps(PretendSteps.Fine), Limit(5));

            var queued = await coordinator.StartAsync(Request());

            Assert.Equal(RunState.Queued, queued.State);

            Assert.True((await coordinator.DiscardAsync(holder.Id))!.Succeeded);

            var finished = await WaitUntil(store, queued.Id, run => run.State.IsEnded());

            Assert.Equal(RunState.Finished, finished.State);
            Assert.False(coordinator.Queue().Held);

            await EndedAndDiscarded(coordinator, store, queued.Id);
        });
    }
}
