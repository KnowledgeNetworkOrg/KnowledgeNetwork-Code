using Dapper;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.Startup;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Storage;

/// <summary>
/// The wipe of a runs database this version will not read, on a temporary folder rather than any
/// real data folder: it releases the runs' working copies and deletes three files, and nothing else.
/// </summary>
[Collection(TestsThatEmptyEverySqlitePool.Name)]
public sealed class RunsDatabaseWipeTests : IDisposable
{
    private readonly TempFolder _folder = new("kn-wipe-");
    private readonly string _root;
    private readonly string _database;
    private readonly ScriptedGit _git = new();
    private readonly PretendWorkspaces _workspaces = new();

    /// <summary>Held the way the running tool holds it: a wipe deletes only inside a data folder it holds.</summary>
    private readonly InstanceLock _lock;

    public RunsDatabaseWipeTests()
    {
        _root = _folder.Path;
        _database = DataFolder.Resolve(_root).RunsDatabase;
        _lock = InstanceLock.TryAcquire(DataFolder.Resolve(_root))!;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();

        _lock.Dispose();
        _folder.Dispose();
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

        var settings = Touch("settings.json");
        var log = Touch(Path.Combine("logs", "engine.log"));
        var clone = Touch(Path.Combine("workspaces", "repos", "someone", "some-repo", "marker.txt"));

        var result = await NewWipe().WipeAsync(_database);

        result.Released.Select(run => run.RunId).OrderBy(id => id).ShouldBe([first.Id, second.Id]);
        result.PendingWork.ShouldBeEmpty();
        result.NotReleased.ShouldBeEmpty();
        result.UndeletedFiles.ShouldBeEmpty();
        result.DeletedFiles.ShouldContain(_database);

        Directory.Exists(first.Directory).ShouldBeFalse();
        Directory.Exists(second.Directory).ShouldBeFalse();

        RunsDatabaseLayout.FilesToDelete(_database).Count.ShouldBe(3);
        RunsDatabaseLayout.FilesToDelete(_database).ShouldAllBe(file => !File.Exists(file));

        // Still held, so the copy that wiped is never unlocked part-way and a second copy is still
        // refused after the wipe.
        File.Exists(DataFolder.Resolve(_root).LockFile).ShouldBeTrue();
        InstanceLock.TryAcquire(DataFolder.Resolve(_root)).ShouldBeNull();

        // Settings, logs and the shared clones are the things a wipe must never touch.
        File.Exists(settings).ShouldBeTrue();
        File.Exists(log).ShouldBeTrue();
        File.Exists(clone).ShouldBeTrue();
    }

    [Fact]
    public async Task WipeAsync_LockNotHeld_ThrowsAndDeletesNothing()
    {
        // #538: whoever calls it, a copy that does not hold the data folder's lock may be wiping
        // another copy's database and working copies.
        var run = Copy("11111111");

        Add(run);

        _git.HeadByDirectory[run.Directory!] = run.BaseCommit!;
        _lock.Dispose();

        await Should.ThrowAsync<InvalidOperationException>(() => NewWipe().WipeAsync(_database));

        Directory.Exists(run.Directory).ShouldBeTrue();
        File.Exists(_database).ShouldBeTrue();
    }

    [Fact]
    public async Task WipeAsync_RunWithUncommittedChanges_NamesItAndReleasesIt()
    {
        var run = Copy("11111111");

        Add(run);

        _git.StatusByDirectory[run.Directory!] = " M changed.cs\n";
        _git.HeadByDirectory[run.Directory!] = run.BaseCommit!;

        var result = await NewWipe().WipeAsync(_database);

        result.PendingWork.Select(pending => pending.RunId).ShouldBe([run.Id]);
        result.Released.Select(released => released.RunId).ShouldBe([run.Id]);
    }

    [Fact]
    public async Task PreviewAsync_RunWithAnUnpushedCommit_NamesIt()
    {
        var run = Copy("11111111");

        Add(run);

        _git.HeadByDirectory[run.Directory!] = "beefed2";
        _git.PublishedByDirectory[run.Directory!] = run.BaseCommit!;
        _git.AheadByDirectory[run.Directory!] = 1;

        (await Pending()).Select(pending => pending.RunId).ShouldBe([run.Id]);
    }

    [Fact]
    public async Task PreviewAsync_RunWhoseCommitsAreAllPushed_DoesNotNameIt()
    {
        var run = Copy("11111111");

        Add(run);

        _git.HeadByDirectory[run.Directory!] = "beefed2";
        _git.PublishedByDirectory[run.Directory!] = "beefed2";

        (await Pending()).ShouldBeEmpty();
    }

    [Fact]
    public async Task PreviewAsync_RunWithNoCopyOnGitHubButANewCommit_NamesIt()
    {
        var run = Copy("11111111");

        Add(run);

        _git.HeadByDirectory[run.Directory!] = "beefed2";

        (await Pending()).Select(pending => pending.RunId).ShouldBe([run.Id]);
    }

    [Fact]
    public async Task PreviewAsync_GitCannotAnswer_NamesIt()
    {
        var run = Copy("11111111");

        Add(run);

        _git.UnanswerableDirectories.Add(run.Directory!);

        (await Pending()).Select(pending => pending.RunId).ShouldBe([run.Id]);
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

        (await Pending()).Select(pending => pending.RunId).ShouldBe([run.Id]);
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

        preview.PendingWork.Select(pending => pending.RunId).ShouldBe([run.Id]);
        preview.UnlistedWork.ShouldBe([orphan]);
    }

    [Fact]
    public async Task PreviewAsync_RunWhoseFolderIsGone_IsNotNamedBecauseThereIsNothingToLose()
    {
        var run = NewRun("11111111", Path.Combine(_root, "workspaces", "runs", "11111111"));

        Add(run);

        // Were the folder looked at, git's failure to find it would name the run.
        _git.UnanswerableDirectories.Add(run.Directory!);

        (await Pending()).ShouldBeEmpty();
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

        (await Pending()).Select(pending => pending.RunId).ShouldBe([run.Id]);
    }

    [Fact]
    public async Task PreviewAsync_CopyOnNoBranch_NamesIt()
    {
        var run = Copy("11111111");

        Add(run);

        _git.BranchByDirectory.Remove(run.Directory!);
        _git.HeadByDirectory[run.Directory!] = "beefed2";
        _git.PublishedByDirectory[run.Directory!] = "beefed2";

        (await Pending()).Select(pending => pending.RunId).ShouldBe([run.Id]);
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

        preview.UnlistedWork.ShouldBe([orphan]);
    }

    [Fact]
    public async Task PreviewAsync_FolderNoRunListsWithCommitsNoRemoteHas_NamesIt()
    {
        var orphan = Path.Combine(_root, "workspaces", "runs", "31-orphan00");

        Directory.CreateDirectory(orphan);

        _git.AheadByDirectory[orphan] = 2;

        (await NewWipe().PreviewAsync(_database)).UnlistedWork.ShouldBe([orphan]);
    }

    [Fact]
    public async Task PreviewAsync_FolderNoRunListsAndGitCannotAnswer_NamesIt()
    {
        var orphan = Path.Combine(_root, "workspaces", "runs", "31-orphan00");

        Directory.CreateDirectory(orphan);

        _git.UnanswerableDirectories.Add(orphan);

        (await NewWipe().PreviewAsync(_database)).UnlistedWork.ShouldBe([orphan]);
    }

    [Fact]
    public async Task PreviewAsync_CleanFolderNoRunLists_IsNotNamed()
    {
        Directory.CreateDirectory(Path.Combine(_root, "workspaces", "runs", "31-orphan00"));

        (await NewWipe().PreviewAsync(_database)).UnlistedWork.ShouldBeEmpty();
    }

    [Fact]
    public async Task PreviewAsync_FolderAListedRunOwns_IsNotAlsoNamedAsUnlisted()
    {
        var run = Copy("11111111");

        Add(run);

        _git.StatusByDirectory[run.Directory!] = " M changed.cs\n";

        var preview = await NewWipe().PreviewAsync(_database);

        preview.PendingWork.Select(pending => pending.RunId).ShouldBe([run.Id]);
        preview.UnlistedWork.ShouldBeEmpty();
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

        preview.RunsListed.ShouldBeFalse();
        preview.UnlistedWork.ShouldBe([orphan]);
    }

    [Fact]
    public async Task WipeAsync_RunWhoseFolderIsGone_StillReleasesItAndRemovesTheFile()
    {
        var run = NewRun("11111111", Path.Combine(_root, "workspaces", "runs", "11111111"));

        Add(run);

        var result = await NewWipe().WipeAsync(_database);

        result.Released.Select(released => released.RunId).ShouldBe([run.Id]);
        File.Exists(_database).ShouldBeFalse();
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

        preview.RunsListed.ShouldBeFalse();
        result.RunsListed.ShouldBeFalse();
        result.Released.ShouldBeEmpty();
        result.PendingWork.ShouldBeEmpty();
        result.UndeletedFiles.ShouldBeEmpty();
        result.DeletedFiles.ShouldContain(_database);
        RunsDatabaseLayout.FilesToDelete(_database).ShouldAllBe(file => !File.Exists(file));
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

        preview.LeftInPlace.Select(left => left.RunId).ShouldBe([run.Id]);
        result.LeftInPlace.Select(left => left.RunId).ShouldBe([run.Id]);
        result.Released.ShouldBeEmpty();
        _workspaces.Released.ShouldBeEmpty();
        File.Exists(marker).ShouldBeTrue();

        // The files still go: only the folder it cannot vouch for is spared.
        File.Exists(_database).ShouldBeFalse();
    }

    [Fact]
    public async Task WipeAsync_RunWhoseCopyIsTheRunsFolderItself_IsNotReleased()
    {
        var runsFolder = Path.Combine(_root, "workspaces", "runs");

        Directory.CreateDirectory(runsFolder);

        var run = NewRun("11111111", runsFolder);

        Add(run);

        var result = await NewWipe().WipeAsync(_database);

        result.LeftInPlace.Select(left => left.RunId).ShouldBe([run.Id]);
        Directory.Exists(runsFolder).ShouldBeTrue();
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

        result.NotReleased.Select(run => run.RunId).ShouldBe([stuck.Id]);
        result.Released.Select(run => run.RunId).ShouldBe([fine.Id]);
        Directory.Exists(stuck.Directory).ShouldBeTrue();
        File.Exists(_database).ShouldBeFalse();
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

        result.NotReleased.Select(run => run.RunId).ShouldBe([held.Id]);
        result.Released.Select(run => run.RunId).ShouldBe([fine.Id]);
        Directory.Exists(held.Directory).ShouldBeTrue();
        File.Exists(_database).ShouldBeFalse();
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

        result.UndeletedFiles.ShouldBe([_database]);
        File.Exists(_database).ShouldBeTrue();

        // Checked before anything is released: a working copy given back cannot be undone, so none
        // goes when the file that has to follow it cannot.
        result.Released.ShouldBeEmpty();
        _workspaces.Released.ShouldBeEmpty();
        Directory.Exists(run.Directory).ShouldBeTrue();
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
        result.UndeletedFiles.ShouldContain(sideFile);
        result.UndeletedFiles.ShouldContain(_database);
        File.Exists(_database).ShouldBeTrue();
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

        var refusal = Should.Throw<RunsDatabaseRefusedException>(() => new SqliteRunStore(_database, NullLogger<SqliteRunStore>.Instance, TimeProvider.System)).ShouldBeOfType<RunsDatabaseRefusedException>();

        refusal.Problem.ShouldBe(RunsDatabaseProblem.Older);

        _git.HeadByDirectory[run.Directory!] = run.BaseCommit!;

        var result = await NewWipe().WipeAsync(refusal.DatabasePath);

        result.Released.Select(released => released.RunId).ShouldBe([run.Id]);

        var fresh = new SqliteRunStore(_database, NullLogger<SqliteRunStore>.Instance, TimeProvider.System);

        fresh.All().ShouldBeEmpty();

        using var after = new SqliteConnection($"Data Source={_database}");

        after.ExecuteScalar<long>("PRAGMA user_version").ShouldBe(RunsDatabaseLayout.Version);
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

        (await real.RunAsync(cache, ["worktree", "list", "--porcelain"])).StandardOutput.ShouldContain("31-11111111", Case.Sensitive);

        var options = Options.Create(new WorkspaceOptions { Root = Path.Combine(_root, "workspaces") });
        var provider = new WorkspaceProvider(real, options, NullLogger<WorkspaceProvider>.Instance);
        var wipe = new RunsDatabaseWipe(provider, real, options, NullLogger<RunsDatabaseWipe>.Instance);

        var result = await wipe.WipeAsync(_database);

        result.Released.Select(released => released.RunId).ShouldBe([run.Id]);
        result.PendingWork.ShouldBeEmpty();
        Directory.Exists(directory).ShouldBeFalse();
        (await real.RunAsync(cache, ["worktree", "list", "--porcelain"])).StandardOutput.ShouldNotContain("31-11111111", Case.Sensitive);

        // The shared clone itself is still there, and the untouched branch went with the copy.
        Directory.Exists(Path.Combine(cache, ".git")).ShouldBeTrue();
        (await real.RunAsync(cache, ["branch", "--list", branch])).StandardOutput.Trim().ShouldBe("");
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
        new SqliteRunStore(_database, NullLogger<SqliteRunStore>.Instance, TimeProvider.System).Add(run);

    private string Touch(string relativePath)
    {
        var path = Path.Combine(_root, relativePath);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "kept");

        return path;
    }

    private static Run NewRun(string id, string directory) =>
        RunBuilder.Usual()
            .Identified(id)
            .ForCard(31, "The agent steps", "https://github.com/someone/some-repo/issues/31")
            .OnBoardItem("PVTI_abc123")
            .OnBranch($"run/31-the-agent-steps-{id}")
            .InDirectory(directory)
            .CutFrom("main", "9f3b0cb0000000000000000000000000000000000")
            .OpeningPullRequest(42, "https://github.com/someone/some-repo/pull/42")
            .Build();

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
