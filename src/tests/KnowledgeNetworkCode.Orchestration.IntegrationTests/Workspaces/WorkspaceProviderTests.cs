using Dapper;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Startup;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Workspaces;

/// <summary>
/// Rebuilding a working-copy handle from what a run stored, sweeping away the working copies no
/// stored run names, and making the shared clone a working copy starts from.
/// </summary>
/// <remarks>
/// Rebuilding runs no git. The sweep and the clone are exercised with real git in a throwaway
/// folder, and the clone is pointed at a local repository rather than GitHub, so nothing touches
/// a network. Every test's workspace root is a temporary folder named in the options, never the
/// machine's own <c>%LocalAppData%\KnowledgeNetwork-Code</c>, which holds the working copy of
/// whatever tool launched these tests.
/// </remarks>
public sealed class WorkspaceProviderTests
{
    [Fact]
    public void Rebuild_Always_FindsSharedCloneWhereCreateAsyncPutIt()
    {
        var root = Path.Combine(Path.GetTempPath(), "kn-workspaces-not-created");
        var directory = Path.Combine(root, "runs", "31-a3f21b9c");
        var startedAt = DateTimeOffset.UtcNow;

        var workspace = NewProvider(root).Rebuild(
            "someone/some-repo",
            directory,
            "run/31-the-agent-steps-a3f21b9c",
            "main",
            "9f3b0cbdeadbeef0000000000000000000000000",
            startedAt);

        workspace.CachePath.ShouldBe(Path.Combine(root, "repos", "someone", "some-repo"));
        workspace.Id.ShouldBe("a3f21b9c");
        workspace.Repository.ShouldBe("someone/some-repo");
        workspace.Directory.ShouldBe(directory);
        workspace.Branch.ShouldBe("run/31-the-agent-steps-a3f21b9c");
        workspace.BaseBranch.ShouldBe("main");
        workspace.BaseCommit.ShouldBe("9f3b0cbdeadbeef0000000000000000000000000");
        workspace.CreatedAt.ShouldBe(startedAt);

        // Rebuilding is bookkeeping only; it must never make folders appear.
        Directory.Exists(root).ShouldBeFalse();
    }

    [Theory]
    [InlineData("not-a-repository")]
    [InlineData("someone/../escape")]
    [InlineData("../someone/some-repo")]
    [InlineData("someone/some-repo/extra")]
    public void Rebuild_InvalidRepositoryName_Throws(string repository)
    {
        var provider = NewProvider(Path.Combine(Path.GetTempPath(), "kn-workspaces-not-created"));

        Should.Throw<WorkspaceException>(() => provider.Rebuild(
            repository,
            Path.Combine(Path.GetTempPath(), "31-a3f21b9c"),
            "run/31-a3f21b9c",
            "main",
            "9f3b0cbdeadbeef0000000000000000000000000",
            DateTimeOffset.UtcNow)).ShouldBeOfType<WorkspaceException>();
    }

    [Fact]
    public void Rebuild_FolderInAnotherDataFolder_Throws()
    {
        // A runs database copied from another data folder names that folder's working copies, and
        // releasing or retrying one would change another copy's work (#538).
        var mine = DataFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-data-mine"));
        var theirs = DataFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-data-theirs"));

        Should.Throw<WorkspaceException>(() => NewProvider(mine.Workspaces).Rebuild(
            "someone/some-repo",
            Path.Combine(theirs.RunsFolder, "31-a3f21b9c"),
            "run/31-the-agent-steps-a3f21b9c",
            "main",
            "9f3b0cbdeadbeef0000000000000000000000000",
            DateTimeOffset.UtcNow)).Message.ShouldContain("not this copy's to use", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task ReleaseAsync_LockNotHeld_ThrowsAndLeavesTheFolder()
    {
        using var workspace = await TempWorkspace.NewAsync("33-df75be8e");

        var kept = Path.Combine(workspace.Runs, "33-df75be8e");
        var head = await workspace.Git.RunAsync(workspace.Clone, ["rev-parse", "main"]);
        var provider = NewProvider(workspace.Root, workspace.Git);
        var handle = provider.Rebuild(
            "someone/some-repo", kept, "run/33-df75be8e", "main", head.StandardOutput.Trim(), DateTimeOffset.UtcNow);

        workspace.LetGoOfTheLock();

        await Should.ThrowAsync<WorkspaceException>(() => provider.ReleaseAsync(handle));

        Directory.Exists(kept).ShouldBeTrue();
    }

    [NeedsGitFact]
    public async Task CreateAsync_LeftoverFromACutOffClone_ClonesAfresh()
    {
        // A clone cut off partway leaves the sibling it was made in behind, with a .git in it. The
        // next run must clear it away and clone again.
        using var origin = await PreparedOriginRepository.NewAsync(
            PreparedOriginRepository.Shape.BaseOnTheRunBranch);
        using var root = new TempFolder("kn-clone-");

        var cache = Path.Combine(root.Path, "repos", "someone", "some-repo");
        var leftover = cache + ".cloning";

        var realGit = RealGitRunnerBuilder.Build();
        Directory.CreateDirectory(leftover);
        await realGit.RunAsync(leftover, ["init"]);

        var git = new LocalOriginGitRunner(
            realGit,
            "https://github.com/someone/some-repo.git",
            origin.Origin);

        var workspace = await NewProvider(root.Path, git).CreateAsync(new WorkspaceRequest
        {
            Repository = "someone/some-repo",
            BaseBranch = "main",
        });

        Directory.Exists(leftover).ShouldBeFalse("the leftover from the cut-off clone should be gone");
        Directory.Exists(Path.Combine(cache, ".git")).ShouldBeTrue("the cache should be a real clone");
        Directory.Exists(workspace.Directory).ShouldBeTrue("the working copy should exist");
    }

    [Fact]
    public async Task CreateAsync_GateHeldPastTheLimit_GivesUpWithASentence()
    {
        // A create whose git never returns holds the repository's gate. A second create on the same
        // repository must give up with the sentence rather than wait for ever.
        using var root = new TempFolder("kn-gate-");

        var held = new BlockingGit();
        var holding = NewProvider(root.Path, held, gateWait: TimeSpan.FromMinutes(5))
            .CreateAsync(new WorkspaceRequest { Repository = "someone/some-repo", BaseBranch = "main" });

        await held.Started.WaitAsync(TestWaits.StuckAfter);

        var waiting = NewProvider(root.Path, gateWait: TimeSpan.FromMilliseconds(50));

        // The ceiling makes a lost limit fail the test rather than hang the suite.
        var caught = await Should.ThrowAsync<WorkspaceException>(() => waiting
            .CreateAsync(new WorkspaceRequest { Repository = "someone/some-repo", BaseBranch = "main" })
            .WaitAsync(TestWaits.StuckAfter));

        caught.Message.ShouldBe(
            "Another run has held this repository's working copies for more than 20 minutes, "
            + "so this one gave up. Try again.");

        held.Release();

        try
        {
            await holding.WaitAsync(TestWaits.StuckAfter);
        }
        catch (Exception)
        {
            // The holder carries on past the stand-in's empty clone and fails; the test only
            // needed it to hold the gate.
        }
    }

    [Fact]
    public async Task SweepAsync_OneOwnedAndOneUnownedWorktree_RemovesOnlyTheUnowned()
    {
        using var workspace = await TempWorkspace.NewAsync("33-9de10ac5", "33-df75be8e");

        var kept = Path.Combine(workspace.Runs, "33-9de10ac5");
        var gone = Path.Combine(workspace.Runs, "33-df75be8e");

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { kept });

        Directory.Exists(kept).ShouldBeTrue();
        Directory.Exists(gone).ShouldBeFalse();

        var listed = await workspace.Git.RunAsync(workspace.Clone, ["worktree", "list"]);
        listed.StandardOutput.ShouldContain("33-9de10ac5", Case.Sensitive);
        listed.StandardOutput.ShouldNotContain("33-df75be8e", Case.Sensitive);

        var branches = await workspace.Git.RunAsync(workspace.Clone, ["branch", "--list", "run/33-df75be8e"]);
        branches.StandardOutput.ShouldContain("run/33-df75be8e", Case.Sensitive);
    }

    [Fact]
    public async Task SweepAsync_GitRefusesToRemove_DeletesTheFolderAndKeepsItsBranch()
    {
        using var workspace = await TempWorkspace.NewAsync("33-df75be8e");

        var gone = Path.Combine(workspace.Runs, "33-df75be8e");

        // With its record gone from the clone, git no longer knows the folder as a working copy.
        Directory.Delete(Path.Combine(workspace.Clone, ".git", "worktrees", "33-df75be8e"), recursive: true);

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Directory.Exists(gone).ShouldBeFalse();

        var branches = await workspace.Git.RunAsync(workspace.Clone, ["branch", "--list", "run/33-df75be8e"]);
        branches.StandardOutput.ShouldContain("run/33-df75be8e", Case.Sensitive);
    }

    [Fact]
    public async Task SweepAsync_LockedWorktree_RemovesItAndKeepsItsBranch()
    {
        using var workspace = await TempWorkspace.NewAsync("33-df75be8e");

        var gone = Path.Combine(workspace.Runs, "33-df75be8e");
        await workspace.Git.RunAsync(workspace.Clone, ["worktree", "lock", gone]);

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Directory.Exists(gone).ShouldBeFalse();

        var listed = await workspace.Git.RunAsync(workspace.Clone, ["worktree", "list"]);
        listed.StandardOutput.ShouldNotContain("33-df75be8e", Case.Sensitive);

        var branches = await workspace.Git.RunAsync(workspace.Clone, ["branch", "--list", "run/33-df75be8e"]);
        branches.StandardOutput.ShouldContain("run/33-df75be8e", Case.Sensitive);
    }

    [Fact]
    public async Task ReleaseAsync_LockedWorktree_RemovesItAndDeletesItsUntouchedBranch()
    {
        using var workspace = await TempWorkspace.NewAsync("33-df75be8e");

        var gone = Path.Combine(workspace.Runs, "33-df75be8e");
        await workspace.Git.RunAsync(workspace.Clone, ["worktree", "lock", gone]);

        var head = await workspace.Git.RunAsync(workspace.Clone, ["rev-parse", "main"]);
        var provider = NewProvider(workspace.Root, workspace.Git);

        await provider.ReleaseAsync(provider.Rebuild(
            "someone/some-repo",
            gone,
            "run/33-df75be8e",
            "main",
            head.StandardOutput.Trim(),
            DateTimeOffset.UtcNow));

        Directory.Exists(gone).ShouldBeFalse();

        var listed = await workspace.Git.RunAsync(workspace.Clone, ["worktree", "list"]);
        listed.StandardOutput.ShouldNotContain("33-df75be8e", Case.Sensitive);

        var branches = await workspace.Git.RunAsync(workspace.Clone, ["branch", "--list", "run/33-df75be8e"]);
        branches.StandardOutput.ShouldNotContain("run/33-df75be8e", Case.Sensitive);
    }

    [NeedsGitFactTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReleaseAsync_BranchWithCommits_IsDeletedOnlyWhenAsked(bool deleteBranch)
    {
        using var workspace = await TempWorkspace.NewAsync("33-df75be8e");

        var folder = Path.Combine(workspace.Runs, "33-df75be8e");
        var branch = "run/33-df75be8e";

        await File.WriteAllTextAsync(Path.Combine(folder, "work.txt"), "a change\n");
        await workspace.Git.RunAsync(folder, ["add", "--all"]);
        await workspace.Git.RunAsync(folder, ["commit", "--message", "A commit on the run's branch"]);

        var head = await workspace.Git.RunAsync(workspace.Clone, ["rev-parse", "main"]);
        var provider = NewProvider(workspace.Root, workspace.Git);

        await provider.ReleaseAsync(
            provider.Rebuild(
                "someone/some-repo",
                folder,
                branch,
                "main",
                head.StandardOutput.Trim(),
                DateTimeOffset.UtcNow),
            deleteBranch);

        Directory.Exists(folder).ShouldBeFalse();

        var branches = await workspace.Git.RunAsync(workspace.Clone, ["branch", "--list", branch]);

        if (deleteBranch)
        {
            branches.StandardOutput.ShouldNotContain(branch, Case.Sensitive);
        }
        else
        {
            branches.StandardOutput.ShouldContain(branch, Case.Sensitive);
        }
    }

    [Fact]
    public async Task SweepAsync_OwnedPathDiffersInCaseAndTrailingSeparator_KeepsTheFolder()
    {
        using var workspace = await TempWorkspace.NewAsync("33-9de10ac5");

        var kept = Path.Combine(workspace.Runs, "33-9de10ac5");
        var owned = kept.ToUpperInvariant() + Path.DirectorySeparatorChar;

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { owned });

        Directory.Exists(kept).ShouldBeTrue();
    }

    [Fact]
    public async Task SweepAsync_FolderWithNoGitFile_DeletesIt()
    {
        using var workspace = await TempWorkspace.NewAsync();

        var orphan = Path.Combine(workspace.Runs, "33-interrupted");
        Directory.CreateDirectory(orphan);
        await File.WriteAllTextAsync(Path.Combine(orphan, "half-made.txt"), "x");

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Directory.Exists(orphan).ShouldBeFalse();
    }

    [Fact]
    public async Task SweepAsync_FolderNamedOnlyByADamagedRow_KeepsIt()
    {
        using var workspace = await TempWorkspace.NewAsync("33-9de10ac5");

        var kept = Path.Combine(workspace.Runs, "33-9de10ac5");
        var database = workspace.Data.RunsDatabase;
        var store = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance, TimeProvider.System);
        var run = RunBuilder.Usual().Identified("9de10ac5").ForCard(33, "A card").InDirectory(kept).Build();

        store.Add(run);
        CorruptSteps(database, run.Id);

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(store.Directories(), StringComparer.OrdinalIgnoreCase));

        Directory.Exists(kept).ShouldBeTrue();
    }

    [Fact]
    public async Task SweepAsync_OneFolderCannotBeRemoved_StillRemovesTheOthers()
    {
        using var workspace = await TempWorkspace.NewAsync("33-9de10ac5", "33-df75be8e", "33-aaaaaaaa");

        var kept = Path.Combine(workspace.Runs, "33-9de10ac5");
        var stuck = Path.Combine(workspace.Runs, "33-df75be8e");
        var swept = Path.Combine(workspace.Runs, "33-aaaaaaaa");

        await NewProvider(workspace.Root, new FailingFolderGitRunner(workspace.Git, stuck)).SweepAsync(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { kept });

        Directory.Exists(stuck).ShouldBeTrue();
        Directory.Exists(swept).ShouldBeFalse();
    }

    [Fact]
    public async Task SweepAsync_RunsFolderMissing_DoesNothing()
    {
        var root = Path.Combine(Path.GetTempPath(), $"kn-sweep-missing-{Guid.NewGuid():N}");

        await NewProvider(root).SweepAsync(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Directory.Exists(root).ShouldBeFalse();
    }

    [Fact]
    public async Task SweepAsync_LockNotHeld_LeavesEveryFolder()
    {
        using var workspace = await TempWorkspace.NewAsync("33-df75be8e");

        var unowned = Path.Combine(workspace.Runs, "33-df75be8e");
        workspace.LetGoOfTheLock();

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Directory.Exists(unowned).ShouldBeTrue();
    }

    [Fact]
    public async Task SweepAsync_SecondCopyHoldsAnotherDataFolder_LeavesFirstCopysFolders()
    {
        // The first copy is running and holds its data folder; a second copy holds a data folder of
        // its own, with an empty store, and is pointed at the first copy's working copies (#538).
        using var workspace = await TempWorkspace.NewAsync("33-df75be8e");
        using var second = new TempFolder("kn-second-copy-");

        var firstCopysRun = Path.Combine(workspace.Runs, "33-df75be8e");
        workspace.LetGoOfTheLock();

        // The first copy is another process, so its lock is the open file alone.
        using var firstCopy = new FileStream(
            workspace.Data.LockFile,
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.Read);

        InstanceLock.TryAcquire(workspace.Data).ShouldBeNull();

        using var secondLock = InstanceLock.TryAcquire(DataFolder.Resolve(second.Path));
        secondLock.ShouldNotBeNull();

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Directory.Exists(firstCopysRun).ShouldBeTrue();
    }

    [NeedsGitFact]
    public async Task SweepAsync_FolderNamingAnotherCopysClone_DeletesItWithoutGit()
    {
        // A data folder copied from another keeps working copies whose .git names the other
        // copy's clone; git must not be run in that clone (#538).
        using var theirs = await TempWorkspace.NewAsync("33-df75be8e");
        using var mine = new TempFolder("kn-copied-");
        var data = DataFolder.Resolve(mine.Path);
        var copied = Directory.CreateDirectory(Path.Combine(data.RunsFolder, "33-df75be8e")).FullName;

        File.Copy(Path.Combine(theirs.Runs, "33-df75be8e", ".git"), Path.Combine(copied, ".git"));
        theirs.LetGoOfTheLock();

        using var myLock = InstanceLock.TryAcquire(data);
        var git = Substitute.For<IGitRunner>();

        await NewProvider(data.Workspaces, git).SweepAsync(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Directory.Exists(copied).ShouldBeFalse();
        Directory.Exists(Path.Combine(theirs.Runs, "33-df75be8e")).ShouldBeTrue();
        git.ShouldHaveReceivedNoCallsBut();
    }

    [Fact]
    public async Task SweepAsync_RunsFolderEmpty_DoesNothing()
    {
        using var workspace = await TempWorkspace.NewAsync();

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Directory.GetDirectories(workspace.Runs).ShouldBeEmpty();
    }

    /// <summary>Makes a stored row's steps unreadable, leaving its other columns as they were.</summary>
    private static void CorruptSteps(string database, string id)
    {
        using var connection = new SqliteConnection($"Data Source={database}");
        connection.Open();
        connection.Execute(
            "UPDATE Runs SET Steps = @Steps WHERE Id = @Id", new { Steps = "not json", Id = id });
    }

    private static WorkspaceProvider NewProvider(string root, IGitRunner? git = null, TimeSpan? gateWait = null) =>
        new(
            git ?? RealGitRunnerBuilder.Build(),
            Options.Create(new WorkspaceOptions { Root = root }),
            NullLogger<WorkspaceProvider>.Instance,
            gateWait);

    /// <summary>
    /// A throwaway workspace root with a real shared clone and real worktrees under <c>runs</c>.
    /// Never the machine's own workspace folder, which holds this run's working copy.
    /// </summary>
    private sealed class TempWorkspace : IDisposable
    {
        private readonly TempFolder _folder;

        /// <summary>Held the way the running tool holds it: the sweep deletes only inside a data folder it holds.</summary>
        private readonly InstanceLock _lock;

        private TempWorkspace(DataFolder data, string clone, IGitRunner git, TempFolder folder)
        {
            Data = data;
            Root = data.Workspaces;
            Clone = clone;
            Git = git;
            _folder = folder;
            _lock = InstanceLock.TryAcquire(data)!;
        }

        public DataFolder Data { get; }

        public string Root { get; }

        public string Clone { get; }

        public IGitRunner Git { get; }

        public string Runs => Path.Combine(Root, "runs");

        public void LetGoOfTheLock() => _lock.Dispose();

        public static async Task<TempWorkspace> NewAsync(params string[] folders)
        {
            var temp = new TempFolder("kn-sweep-");
            var data = DataFolder.Resolve(temp.Path);
            var root = data.Workspaces;
            var clone = Path.Combine(root, "repos", "someone", "some-repo");

            Directory.CreateDirectory(clone);

            var git = RealGitRunnerBuilder.Build();

            await git.RunAsync(clone, ["init", "--initial-branch=main"]);
            await git.RunAsync(clone, ["config", "user.name", "Sweep Test"]);
            await git.RunAsync(clone, ["config", "user.email", "tests@example.invalid"]);
            await File.WriteAllTextAsync(Path.Combine(clone, "README.md"), "start\n");
            await git.RunAsync(clone, ["add", "--all"]);
            await git.RunAsync(clone, ["commit", "--message", "First commit"]);

            Directory.CreateDirectory(Path.Combine(root, "runs"));

            foreach (var folder in folders)
            {
                await git.RunAsync(
                    clone,
                    ["worktree", "add", "-b", $"run/{folder}", Path.Combine(root, "runs", folder)]);
            }

            return new TempWorkspace(data, clone, git, temp);
        }

        public void Dispose()
        {
            // The pool otherwise keeps a runs database open and the delete fails.
            SqliteFiles.LetGoOfDatabasesIn(_folder.Path);

            _lock.Dispose();
            _folder.Dispose();
        }
    }

    /// <summary>Real git, except that a command naming one folder cannot be run at all.</summary>
    private sealed class FailingFolderGitRunner(IGitRunner inner, string folder) : IGitRunner
    {
        public Task<ProcessResult> RunAsync(
            string workingDirectory,
            IReadOnlyList<string> args,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) =>
            Refuses(args)
                ? throw new GitCommandException("git could not be run.")
                : inner.RunAsync(workingDirectory, args, timeout, cancellationToken);

        public Task<ProcessResult> TryRunAsync(
            string workingDirectory,
            IReadOnlyList<string> args,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) =>
            Refuses(args)
                ? throw new GitCommandException("git could not be run.")
                : inner.TryRunAsync(workingDirectory, args, timeout, cancellationToken);

        private bool Refuses(IReadOnlyList<string> args) =>
            args.Any(arg => arg.Contains(folder, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Git that holds its first command open until the test releases it.</summary>
    private sealed class BlockingGit : IGitRunner
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public void Release() => _release.TrySetResult();

        public async Task<ProcessResult> RunAsync(
            string workingDirectory,
            IReadOnlyList<string> args,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default)
        {
            _started.TrySetResult();

            await _release.Task.WaitAsync(cancellationToken);

            return new ProcessResult(0, "", "");
        }

        public Task<ProcessResult> TryRunAsync(
            string workingDirectory,
            IReadOnlyList<string> args,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) =>
            RunAsync(workingDirectory, args, timeout, cancellationToken);
    }
}
