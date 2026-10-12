using Dapper;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Startup;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The wipe of a runs database this version will not read, on a temporary folder rather than any
/// real data folder: it releases the runs' working copies and deletes three files, and nothing else.
/// </summary>
[Collection(TestsUsingARealSqliteFile.Name)]
public sealed class RunsDatabaseWipeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("kn-wipe-").FullName;
    private readonly string _database;
    private readonly ScriptedGit _git = new();
    private readonly PretendWorkspaces _workspaces = new();

    public RunsDatabaseWipeTests() => _database = Path.Combine(_root, "runs.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();

        try
        {
            // Git leaves read-only object files behind, which a plain recursive delete refuses.
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public async Task WipeAsync_RunsWithNoPendingWork_ReleasesEachAndRemovesTheThreeFiles()
    {
        var first = Copy("11111111");
        var second = Copy("22222222");

        Add(first);
        Add(second);

        _git.HeadByDirectory[first.Directory!] = first.BaseCommit!;
        _git.HeadByDirectory[second.Directory!] = second.BaseCommit!;

        // Held the way the running tool holds it, so the wipe is shown to leave it alone and the
        // copy that is wiping is never unlocked part-way.
        using var instanceLock = InstanceLock.TryAcquire(InstanceLock.PathFor(_database));

        Assert.NotNull(instanceLock);

        var settings = Touch("settings.json");
        var log = Touch(Path.Combine("logs", "engine.log"));
        var clone = Touch(Path.Combine("workspaces", "repos", "someone", "some-repo", "marker.txt"));

        var result = await NewWipe().WipeAsync(_database);

        Assert.Equal([first.Id, second.Id], result.Released.Select(run => run.RunId).OrderBy(id => id));
        Assert.Empty(result.PendingWork);
        Assert.Empty(result.NotReleased);
        Assert.Empty(result.UndeletedFiles);
        Assert.Contains(_database, result.DeletedFiles);

        Assert.False(Directory.Exists(first.Directory));
        Assert.False(Directory.Exists(second.Directory));

        Assert.Equal(3, RunsDatabaseLayout.FilesToDelete(_database).Count);
        Assert.All(RunsDatabaseLayout.FilesToDelete(_database), file => Assert.False(File.Exists(file)));

        // Still held, so a second copy is still refused after the wipe.
        Assert.True(File.Exists(InstanceLock.PathFor(_database)));
        Assert.Null(InstanceLock.TryAcquire(InstanceLock.PathFor(_database)));

        // Settings, logs and the shared clones are the things a wipe must never touch.
        Assert.True(File.Exists(settings));
        Assert.True(File.Exists(log));
        Assert.True(File.Exists(clone));
    }

    [Fact]
    public async Task WipeAsync_RunWithUncommittedChanges_NamesItAndReleasesIt()
    {
        var run = Copy("11111111");

        Add(run);

        _git.StatusByDirectory[run.Directory!] = " M changed.cs\n";
        _git.HeadByDirectory[run.Directory!] = run.BaseCommit!;

        var result = await NewWipe().WipeAsync(_database);

        Assert.Equal([run.Id], result.PendingWork.Select(pending => pending.RunId));
        Assert.Equal([run.Id], result.Released.Select(released => released.RunId));
    }

    [Fact]
    public async Task PreviewAsync_RunWithAnUnpushedCommit_NamesIt()
    {
        var run = Copy("11111111");

        Add(run);

        _git.HeadByDirectory[run.Directory!] = "beefed2";
        _git.PublishedByDirectory[run.Directory!] = run.BaseCommit!;
        _git.AheadByDirectory[run.Directory!] = 1;

        Assert.Equal([run.Id], (await Pending()).Select(pending => pending.RunId));
    }

    [Fact]
    public async Task PreviewAsync_RunWhoseCommitsAreAllPushed_DoesNotNameIt()
    {
        var run = Copy("11111111");

        Add(run);

        _git.HeadByDirectory[run.Directory!] = "beefed2";
        _git.PublishedByDirectory[run.Directory!] = "beefed2";

        Assert.Empty(await Pending());
    }

    [Fact]
    public async Task PreviewAsync_RunWithNoCopyOnGitHubButANewCommit_NamesIt()
    {
        var run = Copy("11111111");

        Add(run);

        _git.HeadByDirectory[run.Directory!] = "beefed2";

        Assert.Equal([run.Id], (await Pending()).Select(pending => pending.RunId));
    }

    [Fact]
    public async Task PreviewAsync_GitCannotAnswer_NamesIt()
    {
        var run = Copy("11111111");

        Add(run);

        _git.UnanswerableDirectories.Add(run.Directory!);

        Assert.Equal([run.Id], (await Pending()).Select(pending => pending.RunId));
    }

    [Theory]
    [InlineData("status")]
    [InlineData("symbolic-ref")]
    [InlineData("rev-parse HEAD")]
    [InlineData("rev-list")]
    public async Task PreviewAsync_OneGitQuestionFailsWhileTheRestAnswerCleanly_NamesIt(string failing)
    {
        // Everything else says "all pushed, nothing changed", so only the failing question can
        // be what names the run: a question git could not answer must never read as "no work".
        var run = Copy("11111111");

        Add(run);

        _git.HeadByDirectory[run.Directory!] = "beefed2";
        _git.PublishedByDirectory[run.Directory!] = "beefed2";
        _git.FailingCommands.Add((run.Directory!, failing));

        Assert.Equal([run.Id], (await Pending()).Select(pending => pending.RunId));
    }

    [Fact]
    public async Task PreviewAsync_GitThrows_NamesTheRunAndTheUnlistedFolder()
    {
        var run = Copy("11111111");
        var orphan = Path.Combine(_root, "workspaces", "runs", "31-orphan00");

        Directory.CreateDirectory(orphan);
        Add(run);

        _git.ThrowingDirectories.Add(run.Directory!);
        _git.ThrowingDirectories.Add(orphan);

        var preview = await NewWipe().PreviewAsync(_database);

        Assert.Equal([run.Id], preview.PendingWork.Select(pending => pending.RunId));
        Assert.Equal([orphan], preview.UnlistedWork);
    }

    [Fact]
    public async Task PreviewAsync_RunWhoseFolderIsGone_IsNotNamedBecauseThereIsNothingToLose()
    {
        var run = NewRun("11111111", Path.Combine(_root, "workspaces", "runs", "11111111"));

        Add(run);

        // Were the folder looked at, git's failure to find it would name the run.
        _git.UnanswerableDirectories.Add(run.Directory!);

        Assert.Empty(await Pending());
    }

    [Fact]
    public async Task PreviewAsync_CopySwitchedToAnotherBranch_NamesIt()
    {
        var run = Copy("11111111");

        Add(run);

        // Everything looks pushed, but only against the wrong branch.
        _git.BranchByDirectory[run.Directory!] = "main";
        _git.HeadByDirectory[run.Directory!] = "beefed2";
        _git.PublishedByDirectory[run.Directory!] = "beefed2";

        Assert.Equal([run.Id], (await Pending()).Select(pending => pending.RunId));
    }

    [Fact]
    public async Task PreviewAsync_CopyOnNoBranch_NamesIt()
    {
        var run = Copy("11111111");

        Add(run);

        _git.BranchByDirectory.Remove(run.Directory!);
        _git.HeadByDirectory[run.Directory!] = "beefed2";
        _git.PublishedByDirectory[run.Directory!] = "beefed2";

        Assert.Equal([run.Id], (await Pending()).Select(pending => pending.RunId));
    }

    [Fact]
    public async Task PreviewAsync_FolderNoRunListsButWithUncommittedChanges_NamesIt()
    {
        // The start-up clean-up that follows a wipe removes every folder no stored run owns, so a
        // folder the file does not list is just as much at risk as one it does.
        var orphan = Path.Combine(_root, "workspaces", "runs", "31-orphan00");

        Directory.CreateDirectory(orphan);

        _git.StatusByDirectory[orphan] = " M changed.cs\n";

        var listed = Copy("11111111");

        Add(listed);

        var preview = await NewWipe().PreviewAsync(_database);

        Assert.Equal([orphan], preview.UnlistedWork);
    }

    [Fact]
    public async Task PreviewAsync_FolderNoRunListsWithCommitsNoRemoteHas_NamesIt()
    {
        var orphan = Path.Combine(_root, "workspaces", "runs", "31-orphan00");

        Directory.CreateDirectory(orphan);

        _git.AheadByDirectory[orphan] = 2;

        Assert.Equal([orphan], (await NewWipe().PreviewAsync(_database)).UnlistedWork);
    }

    [Fact]
    public async Task PreviewAsync_FolderNoRunListsAndGitCannotAnswer_NamesIt()
    {
        var orphan = Path.Combine(_root, "workspaces", "runs", "31-orphan00");

        Directory.CreateDirectory(orphan);

        _git.UnanswerableDirectories.Add(orphan);

        Assert.Equal([orphan], (await NewWipe().PreviewAsync(_database)).UnlistedWork);
    }

    [Fact]
    public async Task PreviewAsync_CleanFolderNoRunLists_IsNotNamed()
    {
        Directory.CreateDirectory(Path.Combine(_root, "workspaces", "runs", "31-orphan00"));

        Assert.Empty((await NewWipe().PreviewAsync(_database)).UnlistedWork);
    }

    [Fact]
    public async Task PreviewAsync_FolderAListedRunOwns_IsNotAlsoNamedAsUnlisted()
    {
        var run = Copy("11111111");

        Add(run);

        _git.StatusByDirectory[run.Directory!] = " M changed.cs\n";

        var preview = await NewWipe().PreviewAsync(_database);

        Assert.Equal([run.Id], preview.PendingWork.Select(pending => pending.RunId));
        Assert.Empty(preview.UnlistedWork);
    }

    [Fact]
    public async Task PreviewAsync_UnreadableListWithAFolderHoldingWork_StillNamesTheFolder()
    {
        using (var connection = new SqliteConnection($"Data Source={_database}"))
        {
            connection.Open();
            connection.Execute("CREATE TABLE Other (Id TEXT); PRAGMA user_version = 9;");
        }

        var orphan = Path.Combine(_root, "workspaces", "runs", "31-orphan00");

        Directory.CreateDirectory(orphan);

        _git.StatusByDirectory[orphan] = " M changed.cs\n";

        var preview = await NewWipe().PreviewAsync(_database);

        Assert.False(preview.RunsListed);
        Assert.Equal([orphan], preview.UnlistedWork);
    }

    [Fact]
    public async Task WipeAsync_RunWhoseFolderIsGone_StillReleasesItAndRemovesTheFile()
    {
        var run = NewRun("11111111", Path.Combine(_root, "workspaces", "runs", "11111111"));

        Add(run);

        var result = await NewWipe().WipeAsync(_database);

        Assert.Equal([run.Id], result.Released.Select(released => released.RunId));
        Assert.False(File.Exists(_database));
    }

    [Fact]
    public async Task WipeAsync_FileWhoseRunsCannotBeRead_RemovesTheFilesAloneAndSaysTheListWasUnreadable()
    {
        using (var connection = new SqliteConnection($"Data Source={_database}"))
        {
            connection.Open();
            connection.Execute("CREATE TABLE Other (Id TEXT); PRAGMA user_version = 9;");
        }

        SqliteConnection.ClearAllPools();

        // Stray side files, as a crashed run of the tool leaves behind.
        File.WriteAllText(_database + "-wal", "x");
        File.WriteAllText(_database + "-shm", "x");

        var preview = await NewWipe().PreviewAsync(_database);
        var result = await NewWipe().WipeAsync(_database);

        Assert.False(preview.RunsListed);
        Assert.False(result.RunsListed);
        Assert.Empty(result.Released);
        Assert.Empty(result.PendingWork);
        Assert.Empty(result.UndeletedFiles);
        Assert.Contains(_database, result.DeletedFiles);
        Assert.All(RunsDatabaseLayout.FilesToDelete(_database), file => Assert.False(File.Exists(file)));
    }

    [Fact]
    public async Task WipeAsync_RunWhoseCopyIsOutsideTheRunsFolder_IsNeitherReleasedNorDeleted()
    {
        // A shared clone, which the wipe must never touch even if a row names it as a working copy.
        var clone = Path.Combine(_root, "workspaces", "repos", "someone", "some-repo");

        Directory.CreateDirectory(clone);

        var marker = Path.Combine(clone, "marker.txt");

        File.WriteAllText(marker, "kept");

        var run = NewRun("11111111", clone);

        Add(run);

        var preview = await NewWipe().PreviewAsync(_database);
        var result = await NewWipe().WipeAsync(_database);

        Assert.Equal([run.Id], preview.LeftInPlace.Select(left => left.RunId));
        Assert.Equal([run.Id], result.LeftInPlace.Select(left => left.RunId));
        Assert.Empty(result.Released);
        Assert.Empty(_workspaces.Released);
        Assert.True(File.Exists(marker));

        // The files still go: only the folder it cannot vouch for is spared.
        Assert.False(File.Exists(_database));
    }

    [Fact]
    public async Task WipeAsync_RunWhoseCopyIsTheRunsFolderItself_IsNotReleased()
    {
        var runsFolder = Path.Combine(_root, "workspaces", "runs");

        Directory.CreateDirectory(runsFolder);

        var run = NewRun("11111111", runsFolder);

        Add(run);

        var result = await NewWipe().WipeAsync(_database);

        Assert.Equal([run.Id], result.LeftInPlace.Select(left => left.RunId));
        Assert.True(Directory.Exists(runsFolder));
    }

    [Fact]
    public async Task WipeAsync_OneCopyWillNotRelease_ReportsItAndStillReleasesTheRestAndWipes()
    {
        var stuck = Copy("11111111");
        var fine = Copy("22222222");

        Add(stuck);
        Add(fine);

        _workspaces.FailToRelease.Add(stuck.Directory!);

        var result = await NewWipe().WipeAsync(_database);

        Assert.Equal([stuck.Id], result.NotReleased.Select(run => run.RunId));
        Assert.Equal([fine.Id], result.Released.Select(run => run.RunId));
        Assert.True(Directory.Exists(stuck.Directory));
        Assert.False(File.Exists(_database));
    }

    [Fact]
    public async Task WipeAsync_CopyIsStillOnDiskAfterRelease_IsReportedNotReleased()
    {
        // The real provider logs a folder it could not delete and carries on, without throwing.
        var held = Copy("11111111");
        var fine = Copy("22222222");

        Add(held);
        Add(fine);

        _workspaces.StayOnDisk.Add(held.Directory!);

        var result = await NewWipe().WipeAsync(_database);

        Assert.Equal([held.Id], result.NotReleased.Select(run => run.RunId));
        Assert.Equal([fine.Id], result.Released.Select(run => run.RunId));
        Assert.True(Directory.Exists(held.Directory));
        Assert.False(File.Exists(_database));
    }

    [Fact]
    public async Task WipeAsync_DatabaseHeldOpen_ReportsItAndReleasesNothing()
    {
        var run = Copy("11111111");

        Add(run);

        SqliteConnection.ClearAllPools();

        // Open without permission to delete, as a database viewer or antivirus scan would hold it.
        using var holder = new FileStream(_database, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        var result = await NewWipe().WipeAsync(_database);

        Assert.Equal([_database], result.UndeletedFiles);
        Assert.True(File.Exists(_database));

        // Checked before anything is released: a working copy given back cannot be undone, so none
        // goes when the file that has to follow it cannot.
        Assert.Empty(result.Released);
        Assert.Empty(_workspaces.Released);
        Assert.True(Directory.Exists(run.Directory));
    }

    [Fact]
    public async Task WipeAsync_SideFileHeldOpen_LeavesTheDatabaseInPlaceToo()
    {
        using (var connection = new SqliteConnection($"Data Source={_database}"))
        {
            connection.Open();
            connection.Execute("CREATE TABLE Other (Id TEXT); PRAGMA user_version = 9;");
        }

        SqliteConnection.ClearAllPools();

        var sideFile = _database + "-wal";

        File.WriteAllText(sideFile, "x");

        using var holder = new FileStream(sideFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        var result = await NewWipe().WipeAsync(_database);

        // The database stays beside the log that would not go, so the next start finds one
        // consistent old file and refuses it again, instead of a fresh database beside an old log.
        Assert.Contains(sideFile, result.UndeletedFiles);
        Assert.Contains(_database, result.UndeletedFiles);
        Assert.True(File.Exists(_database));
    }

    [Fact]
    public async Task WipeAsync_VersionSevenFile_LetsTheStoreOpenAfreshAfterwards()
    {
        var run = Copy("11111111");

        Add(run);

        using (var connection = new SqliteConnection($"Data Source={_database}"))
        {
            connection.Open();
            connection.Execute("PRAGMA user_version = 7;");
        }

        var refusal = Assert.Throws<RunsDatabaseRefusedException>(
            () => new SqliteRunStore(_database, NullLogger<SqliteRunStore>.Instance));

        Assert.Equal(RunsDatabaseProblem.Older, refusal.Problem);

        _git.HeadByDirectory[run.Directory!] = run.BaseCommit!;

        var result = await NewWipe().WipeAsync(refusal.DatabasePath);

        Assert.Equal([run.Id], result.Released.Select(released => released.RunId));

        var fresh = new SqliteRunStore(_database, NullLogger<SqliteRunStore>.Instance);

        Assert.Empty(fresh.All());

        using var after = new SqliteConnection($"Data Source={_database}");

        Assert.Equal(RunsDatabaseLayout.Version, after.ExecuteScalar<long>("PRAGMA user_version"));
    }

    [Fact]
    public async Task WipeAsync_RealWorktree_LeavesNoStaleEntryInTheSharedClone()
    {
        var real = new GitRunner(new ProcessRunner(), NullLogger<GitRunner>.Instance);
        var cache = Path.Combine(_root, "workspaces", "repos", "someone", "some-repo");

        Directory.CreateDirectory(cache);

        await real.RunAsync(cache, ["init", "-b", "main"]);
        await real.RunAsync(
            cache,
            ["-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--allow-empty", "-m", "start"]);

        var baseCommit = (await real.RunAsync(cache, ["rev-parse", "HEAD"])).StandardOutput.Trim();
        var directory = Path.Combine(_root, "workspaces", "runs", "31-11111111");
        var branch = "run/31-the-agent-steps-11111111";

        await real.RunAsync(cache, ["worktree", "add", "-b", branch, directory, baseCommit]);

        var run = NewRun("11111111", directory) with { Branch = branch, BaseCommit = baseCommit };

        Add(run);

        Assert.Contains("31-11111111", (await real.RunAsync(cache, ["worktree", "list", "--porcelain"])).StandardOutput);

        var options = Options.Create(new WorkspaceOptions { Root = Path.Combine(_root, "workspaces") });
        var provider = new WorkspaceProvider(real, options, NullLogger<WorkspaceProvider>.Instance);
        var wipe = new RunsDatabaseWipe(provider, real, options, NullLogger<RunsDatabaseWipe>.Instance);

        var result = await wipe.WipeAsync(_database);

        Assert.Equal([run.Id], result.Released.Select(released => released.RunId));
        Assert.Empty(result.PendingWork);
        Assert.False(Directory.Exists(directory));
        Assert.DoesNotContain("31-11111111", (await real.RunAsync(cache, ["worktree", "list", "--porcelain"])).StandardOutput);

        // The shared clone itself is still there, and the untouched branch went with the copy.
        Assert.True(Directory.Exists(Path.Combine(cache, ".git")));
        Assert.Equal("", (await real.RunAsync(cache, ["branch", "--list", branch])).StandardOutput.Trim());
    }

    private RunsDatabaseWipe NewWipe() => new(
        _workspaces,
        _git,
        Options.Create(new WorkspaceOptions { Root = Path.Combine(_root, "workspaces") }),
        NullLogger<RunsDatabaseWipe>.Instance);

    private async Task<IReadOnlyList<RefusedRunWorkspace>> Pending() =>
        (await NewWipe().PreviewAsync(_database)).PendingWork;

    private Run Copy(string id)
    {
        var directory = Path.Combine(_root, "workspaces", "runs", id);

        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "work.txt"), "work");

        var run = NewRun(id, directory);

        // Checked out on its own branch, which is where a finished run's working copy is left.
        _git.BranchByDirectory[directory] = run.Branch!;

        return run;
    }

    private void Add(Run run) =>
        new SqliteRunStore(_database, NullLogger<SqliteRunStore>.Instance).Add(run);

    private string Touch(string relativePath)
    {
        var path = Path.Combine(_root, relativePath);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "kept");

        return path;
    }

    private static Run NewRun(string id, string directory) => new()
    {
        Id = id,
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
        CardUrl = "https://github.com/someone/some-repo/issues/31",
        ItemId = "PVTI_abc123",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
        NextStepId = Workflow.Default.Steps.Count + 1,
        Branch = $"run/31-the-agent-steps-{id}",
        Directory = directory,
        BaseBranch = "main",
        BaseCommit = "9f3b0cb0000000000000000000000000000000000",
        PullRequestNumber = 42,
        PullRequestUrl = "https://github.com/someone/some-repo/pull/42",
    };

    /// <summary>
    /// Git as the wipe uses it: a directory's status, branch, HEAD, GitHub copy and commits ahead.
    /// </summary>
    private sealed class ScriptedGit : IGitRunner
    {
        /// <summary>Directories where every git command fails, as in a damaged working copy.</summary>
        public HashSet<string> UnanswerableDirectories { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Directories where every git command throws, as a refused start or a timeout would.</summary>
        public HashSet<string> ThrowingDirectories { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// One command that fails in one directory while the rest answer: the directory, then the
        /// start of the command as git is given it, such as "status" or "rev-parse HEAD".
        /// </summary>
        public HashSet<(string Directory, string Command)> FailingCommands { get; } = [];

        public Dictionary<string, string> BranchByDirectory { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> StatusByDirectory { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> HeadByDirectory { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> PublishedByDirectory { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, int> AheadByDirectory { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<ProcessResult> RunAsync(
            string workingDirectory,
            IReadOnlyList<string> args,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) =>
            TryRunAsync(workingDirectory, args, timeout, cancellationToken);

        public Task<ProcessResult> TryRunAsync(
            string workingDirectory,
            IReadOnlyList<string> args,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default)
        {
            if (ThrowingDirectories.Contains(workingDirectory))
            {
                throw new GitCommandException("Pretend git could not be started.");
            }

            if (UnanswerableDirectories.Contains(workingDirectory))
            {
                return Task.FromResult(new ProcessResult(128, "", "fatal: not a git repository"));
            }

            var command = string.Join(' ', args);

            if (FailingCommands.Any(failing =>
                    string.Equals(failing.Directory, workingDirectory, StringComparison.OrdinalIgnoreCase)
                    && command.StartsWith(failing.Command, StringComparison.Ordinal)))
            {
                return Task.FromResult(new ProcessResult(128, "", "fatal: pretend failure"));
            }

            if (args.Count > 0 && args[0] == "symbolic-ref")
            {
                return Task.FromResult(BranchByDirectory.TryGetValue(workingDirectory, out var branch)
                    ? new ProcessResult(0, branch + "\n", "")
                    : new ProcessResult(128, "", "fatal: ref HEAD is not a symbolic ref"));
            }

            if (args.Count > 0 && args[0] == "status")
            {
                return Task.FromResult(new ProcessResult(0, StatusByDirectory.GetValueOrDefault(workingDirectory, ""), ""));
            }

            if (args.Count > 0 && args[0] == "rev-parse")
            {
                if (args.Count > 1 && args[1] == "--verify")
                {
                    return Task.FromResult(PublishedByDirectory.TryGetValue(workingDirectory, out var published)
                        ? new ProcessResult(0, published + "\n", "")
                        : new ProcessResult(1, "", ""));
                }

                return Task.FromResult(new ProcessResult(0, HeadByDirectory.GetValueOrDefault(workingDirectory, "") + "\n", ""));
            }

            if (args.Count > 0 && args[0] == "rev-list")
            {
                return Task.FromResult(new ProcessResult(0, AheadByDirectory.GetValueOrDefault(workingDirectory, 0) + "\n", ""));
            }

            return Task.FromResult(new ProcessResult(0, "", ""));
        }
    }
}
