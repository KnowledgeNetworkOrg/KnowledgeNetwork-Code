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
using Microsoft.Extensions.Time.Testing;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

public sealed partial class RunCoordinatorTests
{
    /// <summary>
    /// Merge still merges and then discards, and the discard undoes nothing: it never asks GitHub,
    /// which may still read the pull request as open, and leaves the card where the merge put it.
    /// </summary>
    [Fact]
    public async Task MergeAsync_FinishedRunWithACard_DiscardsWithoutUndoingAnything()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(
                store, reporter: reporter, pullRequests: pullRequests, branches: branches, board: board);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            Assert.True((await coordinator.MergeAsync(run.Id))!.Succeeded);

            Assert.Equal(["merge"], pullRequests.Calls);
            Assert.Contains(RunMoment.PullRequestMerged, reporter.Told);
            Assert.Empty(branches.Deleted);
            Assert.Empty(board.Moves);
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// A merge in the middle of a discard would merge work the discard is about to undo.
    /// </summary>
    [Fact]
    public async Task MergeAsync_ADiscardHoldsTheSlot_Refuses()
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

            using var coordinator = NewCoordinator(store, pullRequests: pullRequests);

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var discarding = coordinator.DiscardAsync(run.Id);

            await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.MergeAsync(run.Id);

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Null(pullRequests.Merged);

            release.SetResult();

            Assert.True((await discarding)!.Succeeded);
        });
    }

    /// <summary>
    /// A finished run's pass still rebuilds its description and tells the board, for a few seconds
    /// after the Merge button shows. A merge then waits for the pass rather than being refused.
    /// </summary>
    [Fact]
    public async Task MergeAsync_PassStillUnwinding_WaitsForItThenMerges()
    {
        await WithFreshStore(async store =>
        {
            var telling = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            var reporter = new PretendReporter
            {
                WhenTold = moment =>
                {
                    if (moment is not RunMoment.PullRequestOpened)
                    {
                        return Task.CompletedTask;
                    }

                    telling.TrySetResult();

                    return release.Task;
                },
            };

            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), reporter, pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());

            await telling.Task.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(RunState.Finished, store.Find(started.Id)!.State);

            var merging = coordinator.MergeAsync(started.Id);

            await Task.Delay(200);

            Assert.False(merging.IsCompleted);
            Assert.Null(pullRequests.Merged);

            release.SetResult();

            Assert.True((await merging)!.Succeeded);
            Assert.NotNull(pullRequests.Merged);
            Assert.Null(store.Find(started.Id));
        });
    }

    [Fact]
    public async Task MergeAsync_PassStillUnwindingAfterTheWait_RefusesAndMergesNothing()
    {
        // A stuck pass would hold the merge forever, so after the wait it is refused as before.
        await WithFreshStore(async store =>
        {
            var telling = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            var reporter = new PretendReporter
            {
                WhenTold = moment =>
                {
                    if (moment is not RunMoment.PullRequestOpened)
                    {
                        return Task.CompletedTask;
                    }

                    telling.TrySetResult();

                    return release.Task;
                },
            };

            var pullRequests = new PretendPullRequests();
            var clock = new FakeTimeProvider();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), reporter, pullRequests: pullRequests,
                time: clock);

            var started = await coordinator.StartAsync(Request());

            await telling.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var merging = coordinator.MergeAsync(started.Id);

            // The merge's ten-second wait for the pass to unwind ends only when the fake clock moves past it.
            clock.Advance(TimeSpan.FromSeconds(11));

            // Bounded, so a longer wait in the coordinator fails this test instead of hanging it.
            var refused = await merging.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("still stopping", refused.Detail);
            Assert.Null(pullRequests.Merged);

            release.SetResult();

            await Discarded(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task MergeAsync_WaitGivenUp_RefusesAtOnceAndMergesNothing()
    {
        // A browser hanging up or the tool stopping must not be held by a stuck pass.
        await WithFreshStore(async store =>
        {
            var telling = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            var reporter = new PretendReporter
            {
                WhenTold = moment =>
                {
                    if (moment is not RunMoment.PullRequestOpened)
                    {
                        return Task.CompletedTask;
                    }

                    telling.TrySetResult();

                    return release.Task;
                },
            };

            var pullRequests = new PretendPullRequests();

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), reporter, pullRequests: pullRequests);

            var started = await coordinator.StartAsync(Request());

            await telling.Task.WaitAsync(TimeSpan.FromSeconds(10));

            using var givingUp = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

            var refused = await coordinator.MergeAsync(started.Id, givingUp.Token).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.NotNull(refused);
            Assert.False(refused.Succeeded);
            Assert.Contains("still stopping", refused.Detail);
            Assert.Null(pullRequests.Merged);

            release.SetResult();

            await Discarded(coordinator, started.Id);
        });
    }

    /// <summary>
    /// Merging is the last thing a person does with a run, and the only act here they trigger
    /// rather than watch. The pull request is merged, the card may move, and the run goes.
    /// </summary>
    [Fact]
    public async Task MergeAsync_FinishedRun_MergesReportsAndDiscards()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter, pullRequests: pullRequests);

            var run = FinishedRun();
            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.MergeAsync(run.Id);

            Assert.NotNull(result);
            Assert.True(result.Succeeded);

            // The merge names the repository and the pull request, and nothing else.
            Assert.Equal(("someone/some-repo", 50), pullRequests.Merged);

            // The one moment the tool writes because a person chose it: the card is done.
            Assert.Equal([RunMoment.PullRequestMerged], reporter.Told);

            // Nothing is left on the run board. The pull request it was waiting on is merged.
            Assert.Null(store.Find(run.Id));
        });
    }

    [Fact]
    public async Task MergeAsync_RunWithoutPullRequest_RefusesAndKeepsRun()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = NewCoordinator(store, pullRequests: pullRequests);

            var run = NewStoredRun();
            store.Add(run);

            var result = await coordinator.MergeAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("no pull request", result.Detail);

            // GitHub was never asked, and the run is still there.
            Assert.Null(pullRequests.Merged);
            Assert.NotNull(store.Find(run.Id));
        });
    }

    [Fact]
    public async Task MergeAsync_FailedRunWithADraft_RefusesAndKeepsRun()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = NewCoordinator(store, pullRequests: pullRequests);

            // What a run that failed after its draft opened looks like: the number stays on it, so
            // the board keeps linking to the draft it closed, and the state is Failed.
            var run = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Failed(2, "The edit step failed.") with
            {
                PullRequestNumber = 50,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
            };

            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.MergeAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("did not finish", result.Detail);

            // GitHub was never asked, and the run is still there.
            Assert.Null(pullRequests.Merged);
            Assert.NotNull(store.Find(run.Id));
        });
    }

    [Fact]
    public async Task MergeAsync_GitHubRefuses_LeavesRunAlone()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { RefuseMerge = "Pull request is not mergeable." };
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter, pullRequests: pullRequests);

            var run = FinishedRun();
            StoredRuns.AddWithMoves(store, run);

            await Assert.ThrowsAsync<GitHubCliException>(() => coordinator.MergeAsync(run.Id));

            // A refused merge changes nothing: the card is not moved and the run is not forgotten,
            // so the person can see why and try again.
            Assert.Empty(reporter.Told);
            Assert.NotNull(store.Find(run.Id));
        });
    }

    [Fact]
    public async Task MergeAsync_NoSuchRun_ReturnsNull()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            Assert.Null(await coordinator.MergeAsync("nope"));
        });
    }

    [Fact]
    public async Task MergeAsync_GitHubRefusesForAConflict_SaysSo()
    {
        // GitHub refusing a merge for a conflict is the one refusal the person can act on, so it is
        // said in a sentence about the conflict rather than left as the command-line error.
        await WithFreshStore(async store =>
        {
            // gh 2.95's own words for a conflict, as GhCliRunner wraps them.
            var pullRequests = new PretendPullRequests
            {
                RefuseMerge = "The GitHub CLI exited with code 1: Pull request someone/some-repo#7 is not "
                    + "mergeable: the merge commit cannot be cleanly created.",
            };

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), pullRequests: pullRequests);

            var run = FinishedRun() with { BaseBranch = "main" };

            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.MergeAsync(run.Id);

            Assert.NotNull(result);
            Assert.False(result.Succeeded);
            Assert.Contains("conflicts with main", result.Detail);
        });
    }

    [Theory]
    [InlineData("the base branch policy prohibits the merge")]
    [InlineData("the head branch is not up to date with the base branch")]
    public async Task MergeAsync_GitHubRefusesForAnotherReason_DoesNotCallItAConflict(string reason)
    {
        // gh says "is not mergeable" for these too; calling them a conflict would send the person
        // looking for one that is not there.
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests
            {
                RefuseMerge = $"The GitHub CLI exited with code 1: Pull request someone/some-repo#7 is not "
                    + $"mergeable: {reason}.",
            };

            using var coordinator = Coordinated(
                store, new PretendSteps(PretendSteps.Fine), new PretendPersonSteps(), new PretendLanding(),
                new PretendWorkspaces(), new DefaultWorkflowSource(), pullRequests: pullRequests);

            var run = FinishedRun() with { BaseBranch = "main" };

            StoredRuns.AddWithMoves(store, run);

            await Assert.ThrowsAsync<GitHubCliException>(() => coordinator.MergeAsync(run.Id));
            Assert.NotNull(store.Find(run.Id));
        });
    }
}
