using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorDiscardAsyncTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task DiscardAsync_FinishedRun_ForgetsEventHub()
    {
        // RunToCompletion always discards the run on its way out, which is what this exercises.
        var hub = new PretendEventHub();

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), events: hub);

        hub.Forgotten.ShouldContain(run.Id);
    }

    /// <summary>
    /// A restart loses every working-copy handle held in memory, while the folders stay on disk.
    /// Discard has to give those folders back all the same.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AfterRestart_ReleasesStoredWorkingCopy()
    {
        var folder = new TempFolder("kn-coordinator-");
        var database = Path.Combine(folder.Path, "runs.db");

        try
        {
            var run = RunBuilder.Usual().Build()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Failed(1, "The plan step failed.")
                with
                {
                    Directory = Path.Combine(folder.Path, "runs", "31-aaaaaaaa"),
                    Branch = "run/31-the-agent-steps-aaaaaaaa",
                    BaseBranch = "main",
                    BaseCommit = PretendCommits.Head,
                };

            var first = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance, TimeProvider.System);

            using (new RunCoordinatorBuilder(first)
                .Build())
            {
                StoredRuns.AddWithMoves(first, run);
            }

            // A second coordinator on the same file is what the tool looks like after a restart:
            // the run is stored, but no handle to its working copy is held anywhere.
            var store = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance, TimeProvider.System);
            var workspaces = new PretendWorkspaces();

            using var after = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .Build();

            (await after.DiscardAsync(run.Id))!.Succeeded.ShouldBeTrue();

            await Rested(after.AllWorkUnderWay());

            var released = workspaces.Released.ShouldHaveSingleItem();

            released.Directory.ShouldBe(run.Directory);
            released.Branch.ShouldBe(run.Branch);
            released.BaseCommit.ShouldBe(run.BaseCommit);
            store.Find(run.Id).ShouldBeNull();
        }
        finally
        {
            SqliteFiles.LetGoOfDatabasesIn(folder.Path);

            folder.Dispose();
        }
    }

    [Fact]
    public async Task DiscardAsync_NoWorkingCopy_ReleasesNothing()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new PretendWorkspaces();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .Build();

            var run = RunBuilder.Usual().Build().Failed(0, "The repository could not be copied.");

            StoredRuns.AddWithMoves(store, run);

            (await coordinator.DiscardAsync(run.Id))!.Succeeded.ShouldBeTrue();

            workspaces.Released.ShouldBeEmpty();
            store.Find(run.Id).ShouldBeNull();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkspaces(workspaces)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.Holding.WaitAsync(TestWaits.StuckAfter);

            var refused = await coordinator.DiscardAsync(started.Id);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldContain("has not ended", Case.Sensitive);

            var running = store.Find(started.Id);

            running.ShouldNotBeNull();
            running.State.ShouldBe(RunState.Working);
            Directory.Exists(running.Directory!).ShouldBeTrue();
            workspaces.Released.ShouldBeEmpty();
            steps.IsHolding.ShouldBeTrue();

            (await coordinator.CancelAsync(started.Id))!.Succeeded.ShouldBeTrue();

            await WaitUntil(store, started.Id, run => run.State is RunState.Cancelled);

            await Discarded(coordinator, started.Id);

            store.Find(started.Id).ShouldBeNull();
        });
    }

    /// <summary>A run waiting at a person's step has not ended, so a full or local-only discard refuses it too.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscardAsync_WaitingAtAPersonsStep_RefusesAndKeepsTheRun(bool localOnly)
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new PretendWorkspaces();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithWorkspaces(workspaces)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForDecide(store, started.Id);

            store.Find(started.Id)!.State.ShouldBe(RunState.Idle);

            var refused = await coordinator.DiscardAsync(started.Id, localOnly: localOnly);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldContain("has not ended", Case.Sensitive);
            store.Find(started.Id).ShouldNotBeNull();
            workspaces.Released.ShouldBeEmpty();

            await Cleared(coordinator, started.Id);
        });
    }

    /// <summary>
    /// A failure is recorded before its pass has finished, and a Discard then would race the pass's
    /// tail, so it waits for the pass. The rebuild of the draft after the failure is held.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_FailureRecordedButPassUnwinding_WaitsForThePass()
    {
        await WithFreshStore(async store =>
        {
            var updating = new TaskCompletionSource();
            var release = new TaskCompletionSource();
            var failed = false;

            var pullRequests = new PretendPullRequests
            {
                WhenUpdated = () =>
                {
                    if (!failed)
                    {
                        return Task.CompletedTask;
                    }

                    updating.TrySetResult();

                    return release.Task;
                },
            };

            var steps = new PretendSteps(step =>
            {
                if (step != "Review")
                {
                    return PretendSteps.Fine(step);
                }

                failed = true;

                return new AgentStepResult { Succeeded = false, Detail = "The review step failed." };
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(new ListSource(WorkflowStepsBuilder.OfKinds(
                    RunStepKind.Prepare,
                    RunStepKind.Plan,
                    RunStepKind.Edit,
                    RunStepKind.Review,
                    RunStepKind.Land)))
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State is RunState.Failed);
            await updating.Task.WaitAsync(TestWaits.StuckAfter);

            var discarding = coordinator.DiscardAsync(started.Id);

            await Task.Delay(200);

            discarding.IsCompleted.ShouldBeFalse();
            store.Find(started.Id).ShouldNotBeNull();

            release.SetResult();

            (await discarding)!.Succeeded.ShouldBeTrue();
            store.Find(started.Id).ShouldBeNull();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithPersonSteps(new HoldingPersonSteps(start, release.Task))
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForDecide(store, started.Id);

            var answering = coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback);

            await start.Task.WaitAsync(TestWaits.StuckAfter);

            var refused = await coordinator.DiscardAsync(started.Id);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldContain(PersonActionResult.Busy.Detail, Case.Sensitive);

            release.SetResult();

            (await answering)!.Succeeded.ShouldBeTrue();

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.Holding.WaitAsync(TestWaits.StuckAfter);

            var cancelling = coordinator.CancelAsync(started.Id);

            await recording.Task.WaitAsync(TestWaits.StuckAfter);

            var refused = await coordinator.DiscardAsync(started.Id);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldContain(PersonActionResult.Busy.Detail, Case.Sensitive);
            store.Find(started.Id).ShouldNotBeNull();

            release.SetResult();

            (await cancelling)!.Succeeded.ShouldBeTrue();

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .WithBranches(branches)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var merge = coordinator.MergeAsync(run.Id);

            await merging.Task.WaitAsync(TestWaits.StuckAfter);

            var refused = await coordinator.DiscardAsync(run.Id);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();

            release.SetResult();

            (await merge)!.Succeeded.ShouldBeTrue();
            pullRequests.Closed.ShouldBeNull();
            branches.Deleted.ShouldBeEmpty();
            store.Find(run.Id).ShouldBeNull();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var discarding = coordinator.DiscardAsync(run.Id);

            await asked.Task.WaitAsync(TestWaits.StuckAfter);

            coordinator.Dispose();
            release.SetResult();

            var refused = await discarding;

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldContain("stopping", Case.Sensitive);
            store.Find(run.Id).ShouldNotBeNull();
            workspaces.Released.ShouldBeEmpty();
            pullRequests.Posted.ShouldBeEmpty();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .WithBranches(branches)
                .WithBoard(board)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.DiscardAsync(run.Id);

            result!.Succeeded.ShouldBeTrue();
            pullRequests.Calls.ShouldBe(["state", "close", "comment"]);
            pullRequests.Closed.ShouldBe(("someone/some-repo", 50));
            var note = pullRequests.Posted.ShouldHaveSingleItem();
            note.Number.ShouldBe(31);
            note.Body.ShouldContain("**Discarded:** run `aaaaaaaa`", Case.Sensitive);
            note.Body.ShouldContain(
                "Its pull request, #50, was closed; GitHub keeps its commits at `pull/50/head`",
                Case.Sensitive);
            branches.Deleted.ShouldHaveSingleItem().ShouldBe(("someone/some-repo", run.Branch!));
            board.Moves.ShouldHaveSingleItem().ShouldBe(("PVTI_abc123", "In progress"));
            store.Find(run.Id).ShouldBeNull();
        });
    }

    /// <summary>
    /// A card GitHub will not take the line on is logged and the run forgotten all the same: a run
    /// nobody can clear is worse than a card without the line.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_CardRefusesTheLine_StillForgetsTheRun()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { RefuseComment = "GitHub said no." };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            (await coordinator.DiscardAsync(run.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Posted.ShouldBeEmpty();
            store.Find(run.Id).ShouldBeNull();
        });
    }

    /// <summary>
    /// A done card's leftover run is forgotten on this computer alone: its pull request is not read
    /// or closed, its branch stays, and the card is not moved out of its column.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_LocalOnly_ForgetsTheRunAndLeavesGitHubAlone()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();
            var workspaces = new PretendWorkspaces();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .WithBranches(branches)
                .WithBoard(board)
                .WithWorkspaces(workspaces)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.DiscardAsync(run.Id, localOnly: true);

            result!.Succeeded.ShouldBeTrue();
            workspaces.Released.ShouldHaveSingleItem().Directory.ShouldBe(run.Directory);
            pullRequests.Calls.ShouldBeEmpty();
            pullRequests.Posted.ShouldBeEmpty();
            branches.Deleted.ShouldBeEmpty();
            board.Moves.ShouldBeEmpty();
            store.Find(run.Id).ShouldBeNull();
        });
    }

    /// <summary>
    /// The card goes back to its column on the board it is on, whether or not that board is listed:
    /// the column is the one stored on the run, so undoing a move needs no mapping.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_CardOnAnotherBoard_MovesItBackOnThatBoard()
    {
        await WithFreshStore(async store =>
        {
            var board = new PretendBoardWriter();
            board.Projects["PVTI_abc123"] = "PVT_other";

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(new PretendPullRequests())
                .WithBranches(new PretendBranches())
                .WithBoard(board)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            (await coordinator.DiscardAsync(run.Id))!.Succeeded.ShouldBeTrue();

            board.Moves.ShouldHaveSingleItem().ShouldBe(("PVTI_abc123", "In progress"));
            board.MoveProjects.ShouldBe(["PVT_other"]);
        });
    }

    /// <summary>
    /// A card GitHub no longer has is not moved, and the run is still forgotten: a failed move
    /// never keeps a run.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_CardGitHubNoLongerHas_MovesNothingAndForgets()
    {
        await WithFreshStore(async store =>
        {
            var board = new PretendBoardWriter();
            board.Projects["PVTI_abc123"] = null;

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(new PretendPullRequests())
                .WithBranches(new PretendBranches())
                .WithBoard(board)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            (await coordinator.DiscardAsync(run.Id))!.Succeeded.ShouldBeTrue();

            board.Moves.ShouldBeEmpty();
            store.Find(run.Id).ShouldBeNull();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .WithBranches(branches)
                .WithBoard(board)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            (await coordinator.DiscardAsync(run.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Calls.ShouldBe(["state", "comment"]);
            pullRequests.Posted.ShouldHaveSingleItem().Body.ShouldContain(
                "Its pull request, #50, was closed", Case.Sensitive);
            branches.Deleted.ShouldHaveSingleItem();
            board.Moves.ShouldHaveSingleItem();
            store.Find(run.Id).ShouldBeNull();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .WithBranches(branches)
                .Build();

            var run = RunBuilder.Usual().Build()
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

            (await coordinator.DiscardAsync(run.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Calls.ShouldBe(["comment"]);
            pullRequests.Posted.ShouldHaveSingleItem().Body.ShouldContain(
                "It never opened a pull request.", Case.Sensitive);
            branches.Deleted.ShouldHaveSingleItem().ShouldBe(("someone/some-repo", run.Branch));
            store.Find(run.Id).ShouldBeNull();
        });
    }

    /// <summary>
    /// A run started without a card has no issue to carry the line, so none is written and the run
    /// is forgotten as usual.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_CardWithNoIssue_WritesNoLine()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRunWithCard() with { CardNumber = null };

            StoredRuns.AddWithMoves(store, run);

            (await coordinator.DiscardAsync(run.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Posted.ShouldBeEmpty();
            store.Find(run.Id).ShouldBeNull();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithPullRequests(pullRequests)
                .WithBranches(branches)
                .WithBoard(board)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            (await coordinator.DiscardAsync(run.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Calls.ShouldBe(["state"]);
            pullRequests.Posted.ShouldBeEmpty();
            branches.Deleted.ShouldBeEmpty();
            board.Moves.ShouldBeEmpty();
            store.Find(run.Id).ShouldBeNull();
            workspaces.Released.ShouldHaveSingleItem();
        });
    }

    /// <summary>
    /// Unread, a merged pull request cannot be told from an open one, so nothing is undone and the
    /// run is kept. Once GitHub answers, a second discard closes the pull request and clears it.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_StateUnreadable_UndoesNothingAndKeepsTheRun()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { RefuseState = "GitHub could not be reached." };
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();
            var workspaces = new PretendWorkspaces();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithPullRequests(pullRequests)
                .WithBranches(branches)
                .WithBoard(board)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var refused = await coordinator.DiscardAsync(run.Id);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldContain("could not be closed", Case.Sensitive);

            pullRequests.Closed.ShouldBeNull();
            branches.Deleted.ShouldBeEmpty();
            board.Moves.ShouldBeEmpty();
            store.Find(run.Id).ShouldNotBeNull();
            workspaces.Released.ShouldBeEmpty();
            pullRequests.Posted.ShouldBeEmpty();

            pullRequests.RefuseState = null;

            (await coordinator.DiscardAsync(run.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Closed.ShouldBe(("someone/some-repo", 50));
            pullRequests.Posted.ShouldHaveSingleItem().Body.ShouldContain(
                "**Discarded:** run `aaaaaaaa`", Case.Sensitive);
            store.Find(run.Id).ShouldBeNull();
            workspaces.Released.ShouldHaveSingleItem();
        });
    }

    /// <summary>
    /// The pull request is open but GitHub refuses the close, so the work may still be out there and
    /// the run is kept rather than forgotten.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_CloseFails_KeepsTheRun()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests
            {
                State = PullRequestState.Open,
                RefuseClose = "GitHub said no.",
            };
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();
            var workspaces = new PretendWorkspaces();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithPullRequests(pullRequests)
                .WithBranches(branches)
                .WithBoard(board)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var refused = await coordinator.DiscardAsync(run.Id);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldContain("could not be closed", Case.Sensitive);
            store.Find(run.Id).ShouldNotBeNull();
            workspaces.Released.ShouldBeEmpty();
            branches.Deleted.ShouldBeEmpty();
            board.Moves.ShouldBeEmpty();
            pullRequests.Posted.ShouldBeEmpty();
        });
    }

    /// <summary>
    /// A host that cannot be reached is the network, not GitHub saying the pull request is gone, so
    /// the run is kept: "could not resolve" alone must not read as gone.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_HostUnreachable_KeepsTheRun()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests
            {
                RefuseState = "error connecting to api.github.com: Could not resolve host: api.github.com",
            };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var refused = await coordinator.DiscardAsync(run.Id);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            store.Find(run.Id).ShouldNotBeNull();
        });
    }

    /// <summary>
    /// GitHub's answer that the pull request, or its repository, is not there means nothing is left
    /// open, so the run is cleared like any other undo. The answers are gh's own, checked by hand.
    /// </summary>
    [Theory]
    [InlineData("GraphQL: Could not resolve to a PullRequest with the number of 50. (repository.pullRequest)")]
    [InlineData("GraphQL: Could not resolve to a Repository with the name 'someone/some-repo'. (repository)")]
    public async Task DiscardAsync_PullRequestGoneFromGitHub_ClearsTheRun(string answer)
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { RefuseState = answer };
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .WithBranches(branches)
                .WithBoard(board)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            (await coordinator.DiscardAsync(run.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Closed.ShouldBeNull();
            pullRequests.Posted.ShouldBeEmpty();
            branches.Deleted.ShouldHaveSingleItem();
            board.Moves.ShouldHaveSingleItem();
            store.Find(run.Id).ShouldBeNull();
        });
    }

    /// <summary>
    /// Discarding one run of a card while another is under way leaves the card where it is: moving
    /// it back would make a card that is being worked look ready to start. The line is still written,
    /// because the pull request was closed all the same.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AnotherRunOfTheCardUnderWay_LeavesTheCard()
    {
        await WithFreshStore(async store =>
        {
            var board = new PretendBoardWriter();
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithBoard(board)
                .WithPullRequests(pullRequests)
                .Build();

            var ended = FinishedRunWithCard("aaaaaa01");
            var underWay = RunBuilder.Usual().Identified("aaaaaa02").Build().Succeeded(0, "Copied the repository and cut a branch.") with
            {
                ItemId = ended.ItemId,
                StartedFromStatus = ended.StartedFromStatus,
            };

            StoredRuns.AddWithMoves(store, ended);
            StoredRuns.AddWithMoves(store, underWay);

            store.Find(underWay.Id)!.State.IsEnded().ShouldBeFalse();
            (await coordinator.DiscardAsync(ended.Id))!.Succeeded.ShouldBeTrue();
            board.Moves.ShouldBeEmpty();
            pullRequests.Posted.ShouldHaveSingleItem().Body
                .ShouldContain("**Discarded:** run `aaaaaa01`", Case.Sensitive);
            pullRequests.Posted[0].Body.ShouldContain("was closed", Case.Sensitive);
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
            var pullRequests = new PretendPullRequests();
            // A date nothing else in the test carries, so the line can only have read this clock.
            var clock = new FakeTimeProvider(new DateTimeOffset(2021, 3, 4, 23, 30, 0, TimeSpan.Zero));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithBoard(board)
                .WithPullRequests(pullRequests)
                .WithTime(clock)
                .Build();

            var first = FinishedRunWithCard("aaaaaa01");
            var second = FinishedRunWithCard("aaaaaa02");

            StoredRuns.AddWithMoves(store, first);
            StoredRuns.AddWithMoves(store, second);

            (await coordinator.DiscardAsync(first.Id))!.Succeeded.ShouldBeTrue();
            board.Moves.ShouldHaveSingleItem().ShouldBe(("PVTI_abc123", "In progress"));

            (await coordinator.DiscardAsync(second.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Posted.Count.ShouldBe(2);
            pullRequests.Posted[0].Body.ShouldContain("**Discarded:** run `aaaaaa01`", Case.Sensitive);
            pullRequests.Posted[1].Body.ShouldContain("**Discarded:** run `aaaaaa02`", Case.Sensitive);
            pullRequests.Posted[1].Body.ShouldContain("discarded on 2021-03-04.", Case.Sensitive);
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithBoard(board)
                .Build();

            var noColumn = FinishedRunWithCard("aaaaaa01") with { StartedFromStatus = null };
            var noCard = FinishedRunWithCard("aaaaaa02") with { ItemId = null };

            StoredRuns.AddWithMoves(store, noColumn);
            StoredRuns.AddWithMoves(store, noCard);

            (await coordinator.DiscardAsync(noColumn.Id))!.Succeeded.ShouldBeTrue();
            (await coordinator.DiscardAsync(noCard.Id))!.Succeeded.ShouldBeTrue();

            board.Moves.ShouldBeEmpty();
        });
    }

    /// <summary>
    /// A run that cannot be cleared from the board is worse than a branch left behind, so a branch
    /// deletion or card move that throws lets the steps after it run, and the run still goes.
    /// </summary>
    [Fact]
    public async Task DiscardAsync_AStandInThrows_CarriesOnAndForgets()
    {
        await WithFreshStore(async store =>
        {
            var board = new PretendBoardWriter();

            using (var coordinator = new RunCoordinatorBuilder(store)
                .WithBranches(new PretendBranches("GitHub said no."))
                .WithBoard(board)
                .Build())
            {
                var run = FinishedRunWithCard("aaaaaa02");

                StoredRuns.AddWithMoves(store, run);

                (await coordinator.DiscardAsync(run.Id))!.Succeeded.ShouldBeTrue();
                board.Moves.ShouldHaveSingleItem();
                store.Find(run.Id).ShouldBeNull();
            }

            var workspaces = new PretendWorkspaces();

            using (var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithBoard(new PretendBoardWriter(refuse: "GitHub said no."))
                .Build())
            {
                var run = FinishedRunWithCard("aaaaaa03");

                StoredRuns.AddWithMoves(store, run);

                (await coordinator.DiscardAsync(run.Id))!.Succeeded.ShouldBeTrue();
                workspaces.Released.ShouldHaveSingleItem();
                store.Find(run.Id).ShouldBeNull();
            }
        });
    }

    [Fact]
    public async Task DiscardAsync_RunHoldingTheQueue_StartsTheQueuedRun()
    {
        await WithFreshStore(async store =>
        {
            var holder = HoldingRun(store);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithRunOptions(Limit(5))
                .Build();

            var queued = await coordinator.StartAsync(Request());

            queued.State.ShouldBe(RunState.Queued);

            (await coordinator.DiscardAsync(holder.Id))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, queued.Id);

            finished.State.ShouldBe(RunState.Finished);
            coordinator.Queue().Held.ShouldBeFalse();

            await EndedAndDiscarded(coordinator, store, queued.Id);
        });
    }
}
