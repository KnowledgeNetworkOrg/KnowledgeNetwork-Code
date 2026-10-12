using Dapper;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Rebuilding a working-copy handle from what a run stored, and sweeping away the working copies
/// no stored run names.
/// </summary>
/// <remarks>
/// Rebuilding runs no git, so nothing there clones or touches a network. The sweep is exercised
/// with real git in a throwaway folder. Every test's workspace root is a temporary folder named in
/// the options, never the machine's own <c>%LocalAppData%\KnowledgeNetwork-Code</c>, which holds
/// the working copy of whatever tool launched these tests.
/// </remarks>
[Collection(TestsUsingARealSqliteFile.Name)]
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

        Assert.Equal(Path.Combine(root, "repos", "someone", "some-repo"), workspace.CachePath);
        Assert.Equal("a3f21b9c", workspace.Id);
        Assert.Equal("someone/some-repo", workspace.Repository);
        Assert.Equal(directory, workspace.Directory);
        Assert.Equal("run/31-the-agent-steps-a3f21b9c", workspace.Branch);
        Assert.Equal("main", workspace.BaseBranch);
        Assert.Equal("9f3b0cbdeadbeef0000000000000000000000000", workspace.BaseCommit);
        Assert.Equal(startedAt, workspace.CreatedAt);

        // Rebuilding is bookkeeping only; it must never make folders appear.
        Assert.False(Directory.Exists(root));
    }

    [Theory]
    [InlineData("not-a-repository")]
    [InlineData("someone/../escape")]
    [InlineData("../someone/some-repo")]
    [InlineData("someone/some-repo/extra")]
    public void Rebuild_InvalidRepositoryName_Throws(string repository)
    {
        var provider = NewProvider(Path.Combine(Path.GetTempPath(), "kn-workspaces-not-created"));

        Assert.Throws<WorkspaceException>(() => provider.Rebuild(
            repository,
            Path.Combine(Path.GetTempPath(), "31-a3f21b9c"),
            "run/31-a3f21b9c",
            "main",
            "9f3b0cbdeadbeef0000000000000000000000000",
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task SweepAsync_OneOwnedAndOneUnownedWorktree_RemovesOnlyTheUnowned()
    {
        using var workspace = await TempWorkspace.NewAsync("33-9de10ac5", "33-df75be8e");

        var kept = Path.Combine(workspace.Runs, "33-9de10ac5");
        var gone = Path.Combine(workspace.Runs, "33-df75be8e");

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { kept });

        Assert.True(Directory.Exists(kept));
        Assert.False(Directory.Exists(gone));

        var listed = await workspace.Git.RunAsync(workspace.Clone, ["worktree", "list"]);
        Assert.Contains("33-9de10ac5", listed.StandardOutput);
        Assert.DoesNotContain("33-df75be8e", listed.StandardOutput);

        var branches = await workspace.Git.RunAsync(workspace.Clone, ["branch", "--list", "run/33-df75be8e"]);
        Assert.Contains("run/33-df75be8e", branches.StandardOutput);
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

        Assert.False(Directory.Exists(gone));

        var branches = await workspace.Git.RunAsync(workspace.Clone, ["branch", "--list", "run/33-df75be8e"]);
        Assert.Contains("run/33-df75be8e", branches.StandardOutput);
    }

    [Fact]
    public async Task SweepAsync_LockedWorktree_RemovesItAndKeepsItsBranch()
    {
        using var workspace = await TempWorkspace.NewAsync("33-df75be8e");

        var gone = Path.Combine(workspace.Runs, "33-df75be8e");
        await workspace.Git.RunAsync(workspace.Clone, ["worktree", "lock", gone]);

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.False(Directory.Exists(gone));

        var listed = await workspace.Git.RunAsync(workspace.Clone, ["worktree", "list"]);
        Assert.DoesNotContain("33-df75be8e", listed.StandardOutput);

        var branches = await workspace.Git.RunAsync(workspace.Clone, ["branch", "--list", "run/33-df75be8e"]);
        Assert.Contains("run/33-df75be8e", branches.StandardOutput);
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

        Assert.False(Directory.Exists(gone));

        var listed = await workspace.Git.RunAsync(workspace.Clone, ["worktree", "list"]);
        Assert.DoesNotContain("33-df75be8e", listed.StandardOutput);

        var branches = await workspace.Git.RunAsync(workspace.Clone, ["branch", "--list", "run/33-df75be8e"]);
        Assert.DoesNotContain("run/33-df75be8e", branches.StandardOutput);
    }

    [Fact]
    public async Task SweepAsync_OwnedPathDiffersInCaseAndTrailingSeparator_KeepsTheFolder()
    {
        using var workspace = await TempWorkspace.NewAsync("33-9de10ac5");

        var kept = Path.Combine(workspace.Runs, "33-9de10ac5");
        var owned = kept.ToUpperInvariant() + Path.DirectorySeparatorChar;

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { owned });

        Assert.True(Directory.Exists(kept));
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

        Assert.False(Directory.Exists(orphan));
    }

    [Fact]
    public async Task SweepAsync_FolderNamedOnlyByADamagedRow_KeepsIt()
    {
        using var workspace = await TempWorkspace.NewAsync("33-9de10ac5");

        var kept = Path.Combine(workspace.Runs, "33-9de10ac5");
        var database = Path.Combine(workspace.Root, "runs.db");
        var store = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance);
        var run = StoredRun(kept);

        store.Add(run);
        CorruptSteps(database, run.Id);

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(store.Directories(), StringComparer.OrdinalIgnoreCase));

        Assert.True(Directory.Exists(kept));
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

        Assert.True(Directory.Exists(stuck));
        Assert.False(Directory.Exists(swept));
    }

    [Fact]
    public async Task SweepAsync_RunsFolderMissing_DoesNothing()
    {
        var root = Path.Combine(Path.GetTempPath(), $"kn-sweep-missing-{Guid.NewGuid():N}");

        await NewProvider(root).SweepAsync(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task SweepAsync_RunsFolderEmpty_DoesNothing()
    {
        using var workspace = await TempWorkspace.NewAsync();

        await NewProvider(workspace.Root, workspace.Git).SweepAsync(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.Empty(Directory.GetDirectories(workspace.Runs));
    }

    private static Run StoredRun(string directory) => new()
    {
        Id = "9de10ac5",
        Repository = "someone/some-repo",
        CardNumber = 33,
        CardTitle = "A card",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
        NextStepId = Workflow.Default.Steps.Count + 1,
        Directory = directory,
    };

    /// <summary>Makes a stored row's steps unreadable, leaving its other columns as they were.</summary>
    private static void CorruptSteps(string database, string id)
    {
        using var connection = new SqliteConnection($"Data Source={database}");
        connection.Open();
        connection.Execute(
            "UPDATE Runs SET Steps = @Steps WHERE Id = @Id", new { Steps = "not json", Id = id });
    }

    private static WorkspaceProvider NewProvider(string root, IGitRunner? git = null) =>
        new(
            git ?? new GitRunner(new ProcessRunner(), NullLogger<GitRunner>.Instance),
            Options.Create(new WorkspaceOptions { Root = root }),
            NullLogger<WorkspaceProvider>.Instance);

    /// <summary>
    /// A throwaway workspace root with a real shared clone and real worktrees under <c>runs</c>.
    /// Never the machine's own workspace folder, which holds this run's working copy.
    /// </summary>
    private sealed class TempWorkspace : IDisposable
    {
        private TempWorkspace(string root, string clone, IGitRunner git)
        {
            Root = root;
            Clone = clone;
            Git = git;
        }

        public string Root { get; }

        public string Clone { get; }

        public IGitRunner Git { get; }

        public string Runs => Path.Combine(Root, "runs");

        public static async Task<TempWorkspace> NewAsync(params string[] folders)
        {
            var root = Directory.CreateTempSubdirectory("kn-sweep-").FullName;
            var clone = Path.Combine(root, "repos", "someone", "some-repo");

            Directory.CreateDirectory(clone);

            var git = new GitRunner(new ProcessRunner(), NullLogger<GitRunner>.Instance);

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

            return new TempWorkspace(root, clone, git);
        }

        public void Dispose()
        {
            // The pool otherwise keeps a runs database open and the delete below fails.
            SqliteConnection.ClearAllPools();

            try
            {
                foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(Root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
            {
            }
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
}
