using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorReleaseExpiredRunsAsyncTests : RunCoordinatorTestsBase
{
    private static readonly TimeSpan PastTheDays = TimeSpan.FromDays(15);

    private static readonly TimeSpan ShortOfTheDays = TimeSpan.FromDays(13);

    [Theory]
    [InlineData("failed")]
    [InlineData("cancelled")]
    [InlineData("interrupted")]
    [InlineData("finished")]
    public async Task ReleaseExpiredRunsAsync_EndedRunPastTheDays_ReleasesItKeepingRowAndBranch(string kind)
    {
        await WithFreshStore(async store =>
        {
            using var folder = FolderOnDisk();
            var run = EndedRun(kind, "aaaaaa01", folder.Path);

            StoredRuns.AddWithMoves(store, run);

            var workspaces = new PretendWorkspaces();
            var repositoryFiles = new PretendRepositoryFiles { Head = new("main", PretendCommits.Head) };
            var events = new PretendEventHub();
            var branches = new PretendBranches();
            var board = new PretendBoardWriter();
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithRepositoryFiles(repositoryFiles)
                .WithEvents(events)
                .WithBranches(branches)
                .WithBoard(board)
                .WithPullRequests(pullRequests)
                .WithRunOptions(ReleaseAfter(14))
                .WithTime(ClockAfter(PastTheDays))
                .Build();

            await coordinator.ReleaseExpiredRunsAsync();

            workspaces.ReleasedWithBranch.ShouldHaveSingleItem().Directory.ShouldBe(folder.Path);
            events.Forgotten.ShouldContain(run.Id);

            var row = store.Find(run.Id).ShouldNotBeNull();

            row.Directory.ShouldBeNull();
            row.Branch.ShouldBe(run.Branch);

            branches.Deleted.ShouldBeEmpty();
            board.Moves.ShouldBeEmpty();
            pullRequests.Calls.ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task ReleaseExpiredRunsAsync_RunNotPastTheDays_LeavesIt()
    {
        await WithFreshStore(async store =>
        {
            using var folder = FolderOnDisk();
            var run = EndedRun("failed", "aaaaaa01", folder.Path);

            StoredRuns.AddWithMoves(store, run);

            var workspaces = new PretendWorkspaces();
            var repositoryFiles = new PretendRepositoryFiles { Head = new("main", PretendCommits.Head) };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithRepositoryFiles(repositoryFiles)
                .WithRunOptions(ReleaseAfter(14))
                .WithTime(ClockAfter(ShortOfTheDays))
                .Build();

            await coordinator.ReleaseExpiredRunsAsync();

            workspaces.Released.ShouldBeEmpty();
            store.Find(run.Id)!.Directory.ShouldBe(folder.Path);
            repositoryFiles.Heads.ShouldBe(0);
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ReleaseExpiredRunsAsync_SettingZeroOrLess_LooksAtNothing(int days)
    {
        await WithFreshStore(async store =>
        {
            using var folder = FolderOnDisk();
            var run = EndedRun("failed", "aaaaaa01", folder.Path);

            StoredRuns.AddWithMoves(store, run);

            var workspaces = new PretendWorkspaces();
            var repositoryFiles = new PretendRepositoryFiles { Head = new("main", PretendCommits.Head) };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithRepositoryFiles(repositoryFiles)
                .WithRunOptions(ReleaseAfter(days))
                .WithTime(ClockAfter(TimeSpan.FromDays(365)))
                .Build();

            await coordinator.ReleaseExpiredRunsAsync();

            workspaces.Released.ShouldBeEmpty();
            repositoryFiles.Heads.ShouldBe(0);
        });
    }

    [Theory]
    [InlineData("finished-with-pull-request")]
    [InlineData("working")]
    [InlineData("paused")]
    [InlineData("waiting")]
    public async Task ReleaseExpiredRunsAsync_RunNotEndedOrWithPullRequest_LeavesItAndReadsNothing(string kind)
    {
        await WithFreshStore(async store =>
        {
            using var folder = FolderOnDisk();
            var run = UnreleasedRun(kind, "aaaaaa01", folder.Path, out var pauseAt);

            StoredRuns.AddWithMoves(store, run);

            if (pauseAt is { } at)
            {
                store.Move(run.Id, at, StepEvent.Pause);

                store.Find(run.Id)!.State.ShouldBe(RunState.Paused);
            }

            var workspaces = new PretendWorkspaces();
            var repositoryFiles = new PretendRepositoryFiles { Head = new("main", PretendCommits.Head) };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithRepositoryFiles(repositoryFiles)
                .WithRunOptions(ReleaseAfter(14))
                .WithTime(ClockAfter(TimeSpan.FromDays(365)))
                .Build();

            await coordinator.ReleaseExpiredRunsAsync();

            workspaces.Released.ShouldBeEmpty();
            store.Find(run.Id)!.Directory.ShouldBe(folder.Path);
            repositoryFiles.Heads.ShouldBe(0);
        });
    }

    [Fact]
    public async Task ReleaseExpiredRunsAsync_LeftoverWork_IsCommittedAndPushedBeforeTheRelease()
    {
        await WithFreshStore(async store =>
        {
            using var folder = FolderOnDisk();
            var run = EndedRun("failed", "aaaaaa01", folder.Path);

            StoredRuns.AddWithMoves(store, run);

            var workspaces = new PretendWorkspaces();
            var commits = new OrderedCommits(workspaces, new PretendCommits(), anythingChanged: true);
            var repositoryFiles = new PretendRepositoryFiles { Head = new("main", PretendCommits.Head) };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithCommits(commits)
                .WithRepositoryFiles(repositoryFiles)
                .WithRunOptions(ReleaseAfter(14))
                .WithTime(ClockAfter(PastTheDays))
                .Build();

            await coordinator.ReleaseExpiredRunsAsync();

            var write = commits.Writes.ShouldHaveSingleItem();

            write.Released.ShouldBe(0);
            write.Subject.ShouldStartWith("Left behind by", Case.Sensitive);
            commits.Pushes.ShouldHaveSingleItem().ShouldBe((0, run.Branch));
            workspaces.Released.ShouldHaveSingleItem().Directory.ShouldBe(folder.Path);
        });
    }

    [Fact]
    public async Task ReleaseExpiredRunsAsync_FinishedRunWithLooseFiles_IsReleasedWithoutACommit()
    {
        await WithFreshStore(async store =>
        {
            using var folder = FolderOnDisk();
            var run = EndedRun("finished", "aaaaaa01", folder.Path);

            StoredRuns.AddWithMoves(store, run);

            var workspaces = new PretendWorkspaces();
            var commits = new OrderedCommits(workspaces, new PretendCommits(), anythingChanged: true);
            var repositoryFiles = new PretendRepositoryFiles { Head = new("main", PretendCommits.Head) };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithCommits(commits)
                .WithRepositoryFiles(repositoryFiles)
                .WithRunOptions(ReleaseAfter(14))
                .WithTime(ClockAfter(PastTheDays))
                .Build();

            await coordinator.ReleaseExpiredRunsAsync();

            commits.AnythingChangedCalls.ShouldBe(0);
            commits.Writes.ShouldBeEmpty();
            commits.Pushes.ShouldBeEmpty();
            workspaces.Released.ShouldHaveSingleItem().Directory.ShouldBe(folder.Path);
        });
    }

    [Theory]
    [InlineData("different")]
    [InlineData("missing")]
    [InlineData("unreadable")]
    public async Task ReleaseExpiredRunsAsync_GitHubDoesNotHoldTheLocalTip_ReleasesNothing(string failure)
    {
        await WithFreshStore(async store =>
        {
            using var folder = FolderOnDisk();
            var run = EndedRun("failed", "aaaaaa01", folder.Path);

            StoredRuns.AddWithMoves(store, run);

            var workspaces = new PretendWorkspaces();
            var repositoryFiles = new PretendRepositoryFiles();

            repositoryFiles.Head = failure switch
            {
                "different" => new RepositoryHead("main", "a different tip"),
                "missing" => new RepositoryHead("main", null),
                _ => repositoryFiles.Head,
            };

            if (failure == "unreadable")
            {
                repositoryFiles.Failure = new GitHubCliException("GitHub could not be reached.");
            }

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithRepositoryFiles(repositoryFiles)
                .WithRunOptions(ReleaseAfter(14))
                .WithTime(ClockAfter(PastTheDays))
                .Build();

            await coordinator.ReleaseExpiredRunsAsync();

            workspaces.Released.ShouldBeEmpty();
            store.Find(run.Id)!.Directory.ShouldBe(folder.Path);
        });
    }

    [Fact]
    public async Task ReleaseExpiredRunsAsync_FolderGoneFromDisk_ClearsTheRowAndKeepsTheLocalBranch()
    {
        await WithFreshStore(async store =>
        {
            var folder = new TempFolder("kn-release-");
            var run = EndedRun("failed", "aaaaaa01", folder.Path);

            Directory.Delete(folder.Path, recursive: true);

            StoredRuns.AddWithMoves(store, run);

            var workspaces = new PretendWorkspaces();
            var repositoryFiles = new PretendRepositoryFiles { Head = new("main", PretendCommits.Head) };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithRepositoryFiles(repositoryFiles)
                .WithRunOptions(ReleaseAfter(14))
                .WithTime(ClockAfter(PastTheDays))
                .Build();

            await coordinator.ReleaseExpiredRunsAsync();

            workspaces.ReleasedWithBranch.ShouldBeEmpty();
            workspaces.Released.ShouldHaveSingleItem();
            store.Find(run.Id)!.Directory.ShouldBeNull();
            repositoryFiles.Heads.ShouldBe(0);

            folder.Dispose();
        });
    }

    /// <summary>
    /// A retry pressed while the pass runs holds the one-writer slot, so the pass must leave the
    /// folder alone rather than delete it under the retry's commit.
    /// </summary>
    [Fact]
    public async Task ReleaseExpiredRunsAsync_RunHoldsItsWriterSlot_LeavesIt()
    {
        await WithFreshStore(async store =>
        {
            using var folder = FolderOnDisk();

            var run = EndedRun("failed", "aaaaaa01", folder.Path).WithStep(1, step => step with
            {
                StartedAt = DateTimeOffset.UtcNow,
                StartCommit = PretendCommits.Head,
                Commit = PretendCommits.Head,
            });

            StoredRuns.AddWithMoves(store, run);

            var workspaces = new PretendWorkspaces();
            var commits = new HeldCommits();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithCommits(commits)
                .WithRepositoryFiles(new PretendRepositoryFiles { Head = new("main", PretendCommits.Head) })
                .WithAgentSteps(new WaitingSteps(store, "Plan"))
                .WithRunOptions(ReleaseAfter(14))
                .WithTime(ClockAfter(PastTheDays))
                .Build();

            var retry = coordinator.RetryAsync(run.Id);

            await commits.Started.WaitAsync(TestWaits.StuckAfter);

            await coordinator.ReleaseExpiredRunsAsync();

            workspaces.Released.ShouldBeEmpty();
            store.Find(run.Id)!.Directory.ShouldBe(folder.Path);

            commits.Release();

            (await retry)!.Succeeded.ShouldBeTrue();

            await coordinator.CancelAsync(run.Id);
            await Cleared(coordinator, run.Id);
        });
    }

    [Fact]
    public async Task ReleaseExpiredRunsAsync_ReleaseThrowsForOneRun_StillReleasesTheNext()
    {
        await WithFreshStore(async store =>
        {
            using var firstFolder = FolderOnDisk();
            using var secondFolder = FolderOnDisk();

            // The store lists newest first, so the failing run must start later to be reached first.
            var first = EndedRun("failed", "aaaaaa01", firstFolder.Path) with
            {
                StartedAt = DateTimeOffset.UtcNow,
            };

            var second = EndedRun("failed", "aaaaaa02", secondFolder.Path) with
            {
                StartedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            };

            StoredRuns.AddWithMoves(store, first);
            StoredRuns.AddWithMoves(store, second);

            var workspaces = new PretendWorkspaces();
            workspaces.FailToRelease.Add(firstFolder.Path);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(workspaces)
                .WithRepositoryFiles(new PretendRepositoryFiles { Head = new("main", PretendCommits.Head) })
                .WithRunOptions(ReleaseAfter(14))
                .WithTime(ClockAfter(PastTheDays))
                .Build();

            await coordinator.ReleaseExpiredRunsAsync();

            store.Find(first.Id)!.Directory.ShouldBe(firstFolder.Path);
            store.Find(second.Id)!.Directory.ShouldBeNull();
            workspaces.Released.ShouldHaveSingleItem().Directory.ShouldBe(secondFolder.Path);
        });
    }

    private static FixedOptions<RunOptions> ReleaseAfter(int days) =>
        new(new RunOptions { ReleaseEndedRunsAfterDays = days });

    private static FakeTimeProvider ClockAfter(TimeSpan age) =>
        new(DateTimeOffset.UtcNow.Add(age));

    /// <summary>A throwaway folder carrying a working copy's <c>.git</c> file.</summary>
    private static TempFolder FolderOnDisk()
    {
        var folder = new TempFolder("kn-release-");

        File.WriteAllText(Path.Combine(folder.Path, ".git"), "gitdir: pretend");

        return folder;
    }

    /// <summary>The four kinds of run the pass releases, each with a branch, a folder and a base.</summary>
    private static Run EndedRun(string kind, string id, string directory)
    {
        Run Place(Run run) => run with
        {
            Id = id,
            Branch = $"run/31-the-agent-steps-{id}",
            Directory = directory,
            BaseBranch = "main",
            BaseCommit = PretendCommits.Head,
        };

        return kind switch
        {
            "failed" => Place(RunBuilder.Usual().Build()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Failed(1, "The plan step failed.")),
            "cancelled" => Place(RunBuilder.Usual().Build()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Cancelled(1, "A person cancelled the run.")),
            "interrupted" => Place(RunBuilder.Usual().Build()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Interrupted(1, "The tool stopped.")),
            "finished" => FinishedRunWithCard(id) with
            {
                PullRequestNumber = null,
                PullRequestUrl = null,
                Directory = directory,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind the pass releases."),
        };
    }

    /// <summary>The runs the pass must leave alone, one for each reason it has.</summary>
    private static Run UnreleasedRun(string kind, string id, string directory, out int? pauseAt)
    {
        pauseAt = null;

        Run Place(Run run) => run with
        {
            Id = id,
            Branch = $"run/31-the-agent-steps-{id}",
            Directory = directory,
            BaseBranch = "main",
            BaseCommit = PretendCommits.Head,
        };

        switch (kind)
        {
            case "finished-with-pull-request":
                return FinishedRunWithCard(id) with { Directory = directory };
            case "working":
                return Place(RunBuilder.Usual().Build()
                    .Succeeded(0, "Copied the repository and cut a branch.")
                    .Starting(1));
            case "waiting":
                return Place(RunBuilder.Usual().Build()
                    .Succeeded(0, "Copied the repository and cut a branch."));
            case "paused":
                pauseAt = 2;

                return Place(RunBuilder.WithSteps(
                        StepBuilder.Prepare(),
                        StepBuilder.Plan(),
                        StepBuilder.Decide(RunStepOrigin.ReviewLoop))
                    .Build()
                    .Succeeded(0, "Copied the repository and cut a branch.")
                    .Succeeded(1, "Wrote a plan."));
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind the pass leaves.");
        }
    }

    /// <summary>
    /// Commit answers that record what was written and pushed, and whether the folder was already
    /// released at that moment.
    /// </summary>
    private sealed class OrderedCommits(
        PretendWorkspaces workspaces, PretendCommits inner, bool anythingChanged)
        : DelegatingStepCommits(inner)
    {
        public ConcurrentQueue<(int Released, string Subject)> Writes { get; } = new();

        public ConcurrentQueue<(int Released, string Branch)> Pushes { get; } = new();

        public int AnythingChangedCalls { get; private set; }

        public override Task<bool> AnythingChangedAsync(
            string directory, CancellationToken cancellationToken = default)
        {
            AnythingChangedCalls++;

            return Task.FromResult(anythingChanged);
        }

        public override Task<string> WriteAsync(
            StepCommitRequest request, CancellationToken cancellationToken = default)
        {
            Writes.Enqueue((workspaces.Released.Count, request.Subject));

            return Inner.WriteAsync(request, cancellationToken);
        }

        public override Task<bool> PushAsync(
            string directory, string branch, CancellationToken cancellationToken = default)
        {
            Pushes.Enqueue((workspaces.Released.Count, branch));

            return Inner.PushAsync(directory, branch, cancellationToken);
        }
    }

    /// <summary>
    /// Commit answers whose first "anything changed?" signal waits for the test, so a retry can hold
    /// the run's one-writer slot while the pass tries it.
    /// </summary>
    private sealed class HeldCommits : DelegatingStepCommits
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _asked;

        public HeldCommits()
            : base(new PretendCommits())
        {
        }

        public Task Started => _started.Task;

        public void Release() => _release.TrySetResult();

        public override async Task<bool> AnythingChangedAsync(
            string directory, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _asked) == 1)
            {
                _started.TrySetResult();

                await _release.Task.WaitAsync(cancellationToken);

                return true;
            }

            return await Inner.AnythingChangedAsync(directory, cancellationToken);
        }
    }
}
