using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

/// <summary>
/// The pass that lets go of a run whose pull request merged, or that finished and had its pull
/// request closed, outside the tool.
/// </summary>
/// <remarks>
/// What Discard does to the working copy, the transcript, the moves and the costs is proven by
/// <c>RunCoordinatorDiscardAsyncTests</c>. These tests prove what the pass decides, and that each
/// run goes down the right discard.
/// </remarks>
public sealed class RunCoordinatorLetGoOfMergedAndClosedAsyncTests : RunCoordinatorTestsBase
{
    [Theory]
    [InlineData("finished")]
    [InlineData("failed")]
    [InlineData("cancelled")]
    [InlineData("interrupted")]
    public async Task LetGoOfMergedAndClosedAsync_PullRequestMerged_RemovesRunAndLeavesGitHub(string ended)
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            pullRequests.StateFor(50, PullRequestState.Merged);

            var workspaces = new PretendWorkspaces();
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();
            var reporter = new PretendReporter();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .WithBranches(branches)
                .WithBoard(board)
                .WithReporter(reporter)
                .WithWorkspaces(workspaces)
                .Build();

            var run = Ended(ended);

            StoredRuns.AddWithMoves(store, run);

            await coordinator.LetGoOfMergedAndClosedAsync();

            store.Find(run.Id).ShouldBeNull();
            workspaces.Released.Count.ShouldBe(1);
            pullRequests.Calls.ShouldBe(["states"]);
            pullRequests.Posted.ShouldBeEmpty();
            branches.Deleted.ShouldBeEmpty();
            board.Moves.ShouldBeEmpty();
            reporter.Told.ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task LetGoOfMergedAndClosedAsync_FinishedRunWithClosedPullRequest_DiscardsAndUndoes()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            pullRequests.StateFor(50, PullRequestState.Closed);

            var branches = new PretendBranches();
            var board = new PretendBoardWriter();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .WithBranches(branches)
                .WithBoard(board)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            await coordinator.LetGoOfMergedAndClosedAsync();

            pullRequests.Calls.ShouldBe(["states", "state", "comment"]);
            pullRequests.Closed.ShouldBeNull();
            branches.Deleted.ShouldContain(
                entry => entry.Repository == "someone/some-repo" && entry.Branch == run.Branch);
            board.Moves.ShouldBe([("PVTI_abc123", "In progress")]);

            var posted = pullRequests.Posted.ShouldHaveSingleItem();

            DiscardedRunNote.IsDiscardedRunNote(posted.Body).ShouldBeTrue();
            store.Find(run.Id).ShouldBeNull();
        });
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("cancelled")]
    [InlineData("interrupted")]
    public async Task LetGoOfMergedAndClosedAsync_UnfinishedRunWithClosedPullRequest_LeavesRun(string ended)
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            pullRequests.StateFor(50, PullRequestState.Closed);

            var branches = new PretendBranches();
            var board = new PretendBoardWriter();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .WithBranches(branches)
                .WithBoard(board)
                .Build();

            var run = Ended(ended);

            StoredRuns.AddWithMoves(store, run);

            await coordinator.LetGoOfMergedAndClosedAsync();

            store.Find(run.Id).ShouldNotBeNull();
            pullRequests.Calls.ShouldBe(["states"]);
            pullRequests.Posted.ShouldBeEmpty();
            pullRequests.Closed.ShouldBeNull();
            branches.Deleted.ShouldBeEmpty();
            board.Moves.ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task LetGoOfMergedAndClosedAsync_PullRequestOpen_LeavesRun()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            await coordinator.LetGoOfMergedAndClosedAsync();

            store.Find(run.Id).ShouldNotBeNull();
            pullRequests.Calls.ShouldBe(["states"]);
        });
    }

    [Theory]
    [InlineData("working")]
    [InlineData("idle")]
    public async Task LetGoOfMergedAndClosedAsync_RunNotEnded_LeavesRunAndReadsNothing(string state)
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            pullRequests.StateFor(50, PullRequestState.Merged);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var run = state switch
            {
                "working" => RunBuilder.Usual().Build().Starting(0) with { PullRequestNumber = 50 },
                _ => RunBuilder.Usual().Build()
                    .Succeeded(0, "Copied the repository and cut a branch.") with { PullRequestNumber = 50 },
            };

            StoredRuns.AddWithMoves(store, run);

            await coordinator.LetGoOfMergedAndClosedAsync();

            store.Find(run.Id).ShouldNotBeNull();
            pullRequests.Calls.ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task LetGoOfMergedAndClosedAsync_RunWithoutPullRequest_LeavesRun()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var run = Ended("failed") with { PullRequestNumber = null, PullRequestUrl = null };

            StoredRuns.AddWithMoves(store, run);

            await coordinator.LetGoOfMergedAndClosedAsync();

            store.Find(run.Id).ShouldNotBeNull();
            pullRequests.Calls.ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task LetGoOfMergedAndClosedAsync_PullRequestGone_SkipsOnlyThatRunInOneRequest()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            pullRequests.GoneFor(50);
            pullRequests.StateFor(51, PullRequestState.Merged);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var first = FinishedRunWithCard("aaaaaaaa");
            var second = FinishedRunWithCard("bbbbbbbb") with
            {
                PullRequestNumber = 51,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/51",
            };

            StoredRuns.AddWithMoves(store, first);
            StoredRuns.AddWithMoves(store, second);

            await coordinator.LetGoOfMergedAndClosedAsync();

            store.Find(first.Id).ShouldNotBeNull();
            store.Find(second.Id).ShouldBeNull();
            pullRequests.Calls.ShouldBe(["states"]);

            var asked = pullRequests.StatesAsked.ShouldHaveSingleItem();

            asked.Repository.ShouldBe("someone/some-repo");
            asked.Numbers.Order().ShouldBe([50, 51]);
        });
    }

    [Fact]
    public async Task LetGoOfMergedAndClosedAsync_RequestRefused_SkipsEveryRunOfThatRepositoryOnly()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            pullRequests.RefuseStatesFor("someone/some-repo", "gh: could not reach github.com");
            pullRequests.StateFor(51, PullRequestState.Merged);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var first = FinishedRunWithCard("aaaaaaaa");
            var second = FinishedRunWithCard("bbbbbbbb") with
            {
                Repository = "someone/other-repo",
                PullRequestNumber = 51,
                PullRequestUrl = "https://github.com/someone/other-repo/pull/51",
            };

            StoredRuns.AddWithMoves(store, first);
            StoredRuns.AddWithMoves(store, second);

            await coordinator.LetGoOfMergedAndClosedAsync();

            store.Find(first.Id).ShouldNotBeNull();
            store.Find(second.Id).ShouldBeNull();
            pullRequests.Calls.ShouldBe(["states", "states"]);
        });
    }

    [Fact]
    public async Task LetGoOfMergedAndClosedAsync_RequestKeepsFailing_LogsItOnce()
    {
        await WithFreshStore(async store =>
        {
            var clock = new FakeTimeProvider();
            var logger = new RecordingLogger<RunCoordinator>();
            var pullRequests = new PretendPullRequests();
            pullRequests.RefuseStatesFor("someone/some-repo", "gh: could not reach github.com");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .WithTime(clock)
                .WithLogger(logger)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            await coordinator.LetGoOfMergedAndClosedAsync();
            clock.Advance(TimeSpan.FromMinutes(5));
            await coordinator.LetGoOfMergedAndClosedAsync();
            clock.Advance(TimeSpan.FromMinutes(5));
            await coordinator.LetGoOfMergedAndClosedAsync();

            logger.Entries.Count(entry => entry.Level == LogLevel.Warning).ShouldBe(1);
            logger.Entries.Single(entry => entry.Level == LogLevel.Warning).Message
                .ShouldContain("someone/some-repo");

            // Answered, so the run is read and kept: the next refusal is a new warning.
            pullRequests.RefuseStatesFor("someone/some-repo", null);
            clock.Advance(TimeSpan.FromMinutes(5));
            await coordinator.LetGoOfMergedAndClosedAsync();

            logger.Entries.Count(entry => entry.Level == LogLevel.Warning).ShouldBe(1);

            pullRequests.RefuseStatesFor("someone/some-repo", "gh: could not reach github.com");
            clock.Advance(TimeSpan.FromMinutes(5));
            await coordinator.LetGoOfMergedAndClosedAsync();

            logger.Entries.Count(entry => entry.Level == LogLevel.Warning).ShouldBe(2);
        });
    }

    [Fact]
    public async Task LetGoOfMergedAndClosedAsync_WriterSlotHeld_SkipsRun()
    {
        await WithFreshStore(async store =>
        {
            var asked = new TaskCompletionSource();
            var release = new TaskCompletionSource();
            var first = true;

            var pullRequests = new PretendPullRequests
            {
                WhenStateAsked = () =>
                {
                    if (!first)
                    {
                        return Task.CompletedTask;
                    }

                    first = false;
                    asked.TrySetResult();

                    return release.Task;
                },
            };
            pullRequests.StateFor(50, PullRequestState.Merged);
            pullRequests.StateFor(51, PullRequestState.Merged);

            var reporter = new PretendReporter();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .WithReporter(reporter)
                .Build();

            var held = FinishedRunWithCard("aaaaaaaa");
            var other = FinishedRunWithCard("bbbbbbbb") with
            {
                PullRequestNumber = 51,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/51",
            };

            StoredRuns.AddWithMoves(store, held);
            StoredRuns.AddWithMoves(store, other);

            var merging = coordinator.MergeAsync(held.Id);

            await asked.Task.WaitAsync(TestWaits.StuckAfter);

            await coordinator.LetGoOfMergedAndClosedAsync();

            store.Find(held.Id).ShouldNotBeNull();
            store.Find(other.Id).ShouldBeNull();

            release.SetResult();

            (await merging)!.Succeeded.ShouldBeTrue();
            store.Find(held.Id).ShouldBeNull();
            reporter.Told.Count(moment => moment is RunMoment.PullRequestMerged).ShouldBe(1);
        });
    }

    [Fact]
    public async Task LetGoOfMergedAndClosedAsync_PassRunning_ReturnsAtOnce()
    {
        await WithFreshStore(async store =>
        {
            var asked = new TaskCompletionSource();
            var release = new TaskCompletionSource();
            var first = true;

            var pullRequests = new PretendPullRequests
            {
                WhenStateAsked = () =>
                {
                    if (!first)
                    {
                        return Task.CompletedTask;
                    }

                    first = false;
                    asked.TrySetResult();

                    return release.Task;
                },
            };
            pullRequests.StateFor(50, PullRequestState.Merged);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .Build();

            var run = FinishedRunWithCard();

            StoredRuns.AddWithMoves(store, run);

            var running = coordinator.LetGoOfMergedAndClosedAsync();

            await asked.Task.WaitAsync(TestWaits.StuckAfter);

            var second = coordinator.LetGoOfMergedAndClosedAsync();

            second.IsCompleted.ShouldBeTrue();
            pullRequests.Calls.ShouldBe(["states"]);

            release.SetResult();
            await running;

            store.Find(run.Id).ShouldBeNull();
        });
    }

    [Fact]
    public async Task LetGoOfMergedAndClosedAsync_CalledWithinFiveMinutesOfTheLastPass_ReadsNothing()
    {
        await WithFreshStore(async store =>
        {
            var clock = new FakeTimeProvider();
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithPullRequests(pullRequests)
                .WithTime(clock)
                .Build();

            var first = FinishedRunWithCard("aaaaaaaa");

            StoredRuns.AddWithMoves(store, first);

            await coordinator.LetGoOfMergedAndClosedAsync();

            pullRequests.Calls.ShouldBe(["states"]);

            var second = FinishedRunWithCard("bbbbbbbb") with
            {
                PullRequestNumber = 51,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/51",
            };

            pullRequests.StateFor(51, PullRequestState.Merged);
            StoredRuns.AddWithMoves(store, second);

            clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
            await coordinator.LetGoOfMergedAndClosedAsync();

            pullRequests.Calls.ShouldBe(["states"]);
            store.Find(second.Id).ShouldNotBeNull();

            clock.Advance(TimeSpan.FromSeconds(1));
            await coordinator.LetGoOfMergedAndClosedAsync();

            pullRequests.Calls.ShouldBe(["states", "states"]);
            store.Find(second.Id).ShouldBeNull();
        });
    }

    private static Run Ended(string ended, string id = "aaaaaaaa") => ended switch
    {
        "finished" => FinishedRunWithCard(id),
        "failed" => FinishedRunWithCard(id).Failed(5, "The land failed."),
        "cancelled" => FinishedRunWithCard(id).Cancelled(5, "A person cancelled it."),
        "interrupted" => FinishedRunWithCard(id).Interrupted(5, "The tool stopped."),
        _ => throw new ArgumentOutOfRangeException(nameof(ended)),
    };
}
