using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorMergeAsyncTests : RunCoordinatorTestsBase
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .WithBranches(branches)
                .WithBoard(board)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            (await coordinator.MergeAsync(run.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Calls.ShouldBe(["state", "merge"]);
            reporter.Told.ShouldContain(RunMoment.PullRequestMerged);
            branches.Deleted.ShouldBeEmpty();
            board.Moves.ShouldBeEmpty();
            store.Find(run.Id).ShouldBeNull();
        });
    }

    /// <summary>
    /// A missing picked branch refuses only the card move; the merge goes through and the sentence
    /// comes back as the result's notice.
    /// </summary>
    [Fact]
    public async Task MergeAsync_ReporterReturnsASentence_CarriesItAsTheNotice()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var sentence = "gone is not a branch of owner/name on GitHub. Pick another branch.";
            var reporter = new PretendReporter { Sentence = sentence };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.MergeAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeTrue();
            result.Notice.ShouldBe(sentence);
            pullRequests.Calls.ShouldBe(["state", "merge"]);
            store.Find(run.Id).ShouldBeNull();
        });
    }

    /// <summary>
    /// GitHub may already have merged the pull request while the tool's own call gave up, so Merge
    /// reads the state and finishes without merging a second time.
    /// </summary>
    [Fact]
    public async Task MergeAsync_AlreadyMergedOnGitHub_FinishesWithoutMergingAgain()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { State = PullRequestState.Merged };
            var reporter = new PretendReporter();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            (await coordinator.MergeAsync(run.Id))!.Succeeded.ShouldBeTrue();

            pullRequests.Calls.ShouldBe(["state"]);
            pullRequests.Merged.ShouldBeNull();
            reporter.Told.ShouldContain(RunMoment.PullRequestMerged);
            store.Find(run.Id).ShouldBeNull();
        });
    }

    /// <summary>
    /// A pull request closed on GitHub without being merged has nothing to merge, so Merge refuses
    /// and leaves the run as it was.
    /// </summary>
    [Fact]
    public async Task MergeAsync_ClosedOnGitHub_RefusesAndChangesNothing()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { State = PullRequestState.Closed };
            var reporter = new PretendReporter();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.MergeAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("closed on GitHub without being merged", Case.Sensitive);

            pullRequests.Merged.ShouldBeNull();
            reporter.Told.ShouldBeEmpty();
            store.Find(run.Id)!.State.ShouldBe(RunState.Finished);
        });
    }

    /// <summary>
    /// A GitHub that cannot say whether the pull request is merged leaves Merge with nothing safe to
    /// do, so it refuses and keeps the run.
    /// </summary>
    [Fact]
    public async Task MergeAsync_StateCannotBeRead_RefusesAndChangesNothing()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { RefuseState = "GitHub could not be reached." };
            var reporter = new PretendReporter();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.MergeAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("GitHub could not be asked", Case.Sensitive);

            pullRequests.Merged.ShouldBeNull();
            reporter.Told.ShouldBeEmpty();
            store.Find(run.Id).ShouldNotBeNull();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var discarding = coordinator.DiscardAsync(run.Id);

            await asked.Task.WaitAsync(TestWaits.StuckAfter);

            var refused = await coordinator.MergeAsync(run.Id);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            pullRequests.Merged.ShouldBeNull();

            release.SetResult();

            (await discarding)!.Succeeded.ShouldBeTrue();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await telling.Task.WaitAsync(TestWaits.StuckAfter);

            store.Find(started.Id)!.State.ShouldBe(RunState.Finished);

            var merging = coordinator.MergeAsync(started.Id);

            await Task.Delay(200);

            merging.IsCompleted.ShouldBeFalse();
            pullRequests.Merged.ShouldBeNull();

            release.SetResult();

            (await merging)!.Succeeded.ShouldBeTrue();
            pullRequests.Merged.ShouldNotBeNull();
            store.Find(started.Id).ShouldBeNull();

            await Rested(store.AllWorkUnderWay());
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .WithTime(clock)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await telling.Task.WaitAsync(TestWaits.StuckAfter);

            var merging = coordinator.MergeAsync(started.Id);

            // The merge's ten-second wait for the pass to unwind ends only when the fake clock moves past it.
            clock.Advance(TimeSpan.FromSeconds(11));

            // Bounded, so a longer wait in the coordinator fails this test instead of hanging it.
            var refused = await merging.WaitAsync(TestWaits.StuckAfter);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldContain("still stopping", Case.Sensitive);
            pullRequests.Merged.ShouldBeNull();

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await telling.Task.WaitAsync(TestWaits.StuckAfter);

            using var givingUp = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

            var refused = await coordinator.MergeAsync(started.Id, givingUp.Token).WaitAsync(TestWaits.StuckAfter);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldContain("still stopping", Case.Sensitive);
            pullRequests.Merged.ShouldBeNull();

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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRun();
            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.MergeAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeTrue();

            // The merge names the repository and the pull request, and nothing else.
            pullRequests.Merged.ShouldBe(("someone/some-repo", 50));

            // The one moment the tool writes because a person chose it: the card is done.
            reporter.Told.ShouldBe([RunMoment.PullRequestMerged]);

            // Nothing is left on the run board. The pull request it was waiting on is merged.
            store.Find(run.Id).ShouldBeNull();
        });
    }

    [Fact]
    public async Task MergeAsync_RunWithoutPullRequest_RefusesAndKeepsRun()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var run = RunBuilder.Usual().Build();
            store.Add(run);

            var result = await coordinator.MergeAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("no pull request", Case.Sensitive);

            // GitHub was never asked, and the run is still there.
            pullRequests.Merged.ShouldBeNull();
            store.Find(run.Id).ShouldNotBeNull();
        });
    }

    [Fact]
    public async Task MergeAsync_FailedRunWithADraft_RefusesAndKeepsRun()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            // What a run that failed after its draft opened looks like: the number stays on it, so
            // the board keeps linking to the draft it closed, and the state is Failed.
            var run = RunBuilder.Usual().Build()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Failed(2, "The edit step failed.") with
            {
                PullRequestNumber = 50,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
            };

            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.MergeAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("did not finish", Case.Sensitive);

            // GitHub was never asked, and the run is still there.
            pullRequests.Merged.ShouldBeNull();
            store.Find(run.Id).ShouldNotBeNull();
        });
    }

    [Fact]
    public async Task MergeAsync_GitHubRefuses_LeavesRunAlone()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests { RefuseMerge = "Pull request is not mergeable." };
            var reporter = new PretendReporter();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithReporter(reporter)
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRun();
            StoredRuns.AddWithMoves(store, run);

            (await Should.ThrowAsync<GitHubCliException>(() => coordinator.MergeAsync(run.Id))).ShouldBeOfType<GitHubCliException>();

            // A refused merge changes nothing: the card is not moved and the run is not forgotten,
            // so the person can see why and try again.
            reporter.Told.ShouldBeEmpty();
            store.Find(run.Id).ShouldNotBeNull();
        });
    }

    [Fact]
    public async Task MergeAsync_NoSuchRun_ReturnsNull()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .Build();

            (await coordinator.MergeAsync("nope")).ShouldBeNull();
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRun() with { BaseBranch = "main" };

            StoredRuns.AddWithMoves(store, run);

            var result = await coordinator.MergeAsync(run.Id);

            result.ShouldNotBeNull();
            result.Succeeded.ShouldBeFalse();
            result.Detail.ShouldContain("conflicts with main", Case.Sensitive);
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

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRun() with { BaseBranch = "main" };

            StoredRuns.AddWithMoves(store, run);

            (await Should.ThrowAsync<GitHubCliException>(() => coordinator.MergeAsync(run.Id))).ShouldBeOfType<GitHubCliException>();
            store.Find(run.Id).ShouldNotBeNull();
        });
    }
}
