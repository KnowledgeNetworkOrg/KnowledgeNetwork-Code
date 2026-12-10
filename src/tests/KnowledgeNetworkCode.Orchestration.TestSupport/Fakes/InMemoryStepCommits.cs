using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>
/// A step's commits kept in memory, so a test can put an earlier step's words in directly.
/// </summary>
/// <remarks>
/// A step reads an earlier step's words in one way only, through
/// <see cref="IStepCommits.FileAsync"/>, so a commit made here is indistinguishable from one git
/// made. The checks every store must pass are in <c>StepCommitsContract</c>, run against this and
/// against real git, so the two cannot drift apart. Unlike git, it reads no <c>.gitignore</c>, and
/// it knows a commit only by the full id it handed out, not as <c>HEAD</c> or a short id.
/// </remarks>
internal sealed class InMemoryStepCommits : IStepCommits
{
    private readonly object _gate = new();

    private readonly Dictionary<string, Repository> _repositories = new(StringComparer.Ordinal);

    private long _next;

    /// <summary>Every request written here, with the commit it made, for a test of what was asked.</summary>
    public List<WrittenStepCommit> Written { get; } = [];

    /// <summary>Every branch a push was asked for.</summary>
    public List<string> Pushed { get; } = [];

    /// <summary>Whether a push succeeds. False models a working copy with no remote.</summary>
    public bool PushSucceeds { get; set; }

    /// <summary>What <see cref="ChangedFilesAsync"/> answers.</summary>
    public IReadOnlyList<ChangedFile> ChangedFilesToReturn { get; set; } = [];

    /// <summary>What <see cref="MeasureAsync"/> answers.</summary>
    public DiffSize SizeToReturn { get; set; } = DiffSize.Nothing;

    /// <summary>What <see cref="DiffAsync"/> answers.</summary>
    public string DiffToReturn { get; set; } = "";

    /// <summary>Makes the first commit, a README with <c>start</c>, and writes it to the folder.</summary>
    public void Start(string directory)
    {
        lock (_gate)
        {
            var key = Key(directory);

            if (_repositories.ContainsKey(key))
            {
                return;
            }

            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "README.md"), "start\n");

            _repositories[key] = new Repository();
            _repositories[key].Head = Commit(
                directory,
                null,
                new Dictionary<string, string>(StringComparer.Ordinal) { ["README.md"] = "start\n" });
        }
    }

    /// <summary>
    /// Writes a step's words at the path a real step uses, commits it with <c>AlsoStage</c>, and
    /// returns the commit, so a test can record the step against it.
    /// </summary>
    public async Task<string> SealWordsAsync(Run run, int position, string words)
    {
        var step = run.Steps[position];
        var directory = DirectoryOf(run);
        var path = StepFiles.PathOf(run, step.Id, step);

        await StepFiles.WriteAsync(directory, path, words, CancellationToken.None);

        return await WriteAsync(new StepCommitRequest
        {
            Directory = directory,
            Subject = $"Seal {step.Name}",
            AlsoStage = [path],
        });
    }

    public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(RepositoryAt(directory).Head!.Id);
        }
    }

    public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var repository = RepositoryAt(directory);
            var current = FilesIn(directory);

            return Task.FromResult(Changes(directory, repository.Head!.Snapshot, current).Count > 0);
        }
    }

    public Task<IReadOnlyList<string>> ChangedPathsAsync(
        string directory,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var repository = RepositoryAt(directory);
            var current = FilesIn(directory);
            var paths = Changes(directory, repository.Head!.Snapshot, current)
                .Order(StringComparer.Ordinal)
                .ToList();

            return Task.FromResult<IReadOnlyList<string>>(paths);
        }
    }

    public Task<IReadOnlyList<ChangedFile>> ChangedFilesAsync(
        string directory,
        string baseBranch,
        string baseCommit,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ChangedFilesToReturn);

    public Task<DiffSize> MeasureAsync(
        string directory,
        string from,
        string to,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(SizeToReturn);

    public Task<string> DiffAsync(
        string directory,
        string from,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(DiffToReturn);

    public Task<string> CommitChangeAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!_repositories.TryGetValue(Key(directory), out var repository)
                || !repository.Commits.TryGetValue(commit, out var found))
            {
                return Task.FromResult("");
            }

            var parent = found.Parent is { } id && repository.Commits.TryGetValue(id, out var before)
                ? before.Snapshot
                : new Dictionary<string, string>(StringComparer.Ordinal);

            return Task.FromResult(SnapshotDiff(
                parent,
                found.Snapshot,
                found.Snapshot.Keys.Union(parent.Keys),
                exceptBookkeeping: true));
        }
    }

    /// <summary>
    /// A fake's commits hold one parent, so this models only the first side. The merge case, where
    /// a commit has two, is real git's and is tested there.
    /// </summary>
    public Task<IReadOnlyList<string>> MergeSideChangesAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (paths.Count == 0
                || !_repositories.TryGetValue(Key(directory), out var repository)
                || !repository.Commits.TryGetValue(commit, out var found))
            {
                return Task.FromResult<IReadOnlyList<string>>([]);
            }

            var sides = new List<string>();

            if (found.Parent is { } parentId && repository.Commits.TryGetValue(parentId, out var before))
            {
                sides.Add(SnapshotDiff(
                    before.Snapshot,
                    found.Snapshot,
                    paths.Select(Normalize),
                    exceptBookkeeping: false));
            }

            return Task.FromResult<IReadOnlyList<string>>(sides);
        }
    }

    /// <summary>
    /// A fake's commits hold one parent, so a side's history has no second branch to read. The
    /// merge case, where a commit has two, is real git's and is tested there.
    /// </summary>
    public Task<MergeHistory> MergeHistoryAsync(
        string directory,
        string first,
        string second,
        IReadOnlyList<string> paths,
        int newest,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(MergeHistory.Nothing);

    private static string SnapshotDiff(
        IReadOnlyDictionary<string, string> before,
        IReadOnlyDictionary<string, string> after,
        IEnumerable<string> paths,
        bool exceptBookkeeping)
    {
        var lines = new List<string>();

        foreach (var path in paths
            .Where(path => !exceptBookkeeping || !IsBookkeeping(path))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal))
        {
            before.TryGetValue(path, out var was);
            after.TryGetValue(path, out var now);

            if (was == now)
            {
                continue;
            }

            lines.Add($"diff --git a/{path} b/{path}");

            if (was is not null)
            {
                lines.Add($"-{was.TrimEnd()}");
            }

            if (now is not null)
            {
                lines.Add($"+{now.TrimEnd()}");
            }
        }

        return string.Join(Environment.NewLine, lines);
    }

    public Task<string> FileAsync(
        string directory,
        string commit,
        string path,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(
                _repositories.TryGetValue(Key(directory), out var repository)
                && repository.Commits.TryGetValue(commit, out var found)
                && found.Snapshot.TryGetValue(Normalize(path), out var text)
                    ? text.Trim()
                    : "");
        }
    }

    public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var repository = RepositoryAt(request.Directory);
            var parent = repository.Head!;
            var snapshot = new Dictionary<string, string>(parent.Snapshot, StringComparer.Ordinal);

            if (request.StageEverything)
            {
                // git add --all stages the whole working tree, deletions included.
                foreach (var path in snapshot.Keys.ToList())
                {
                    if (!File.Exists(FullPath(request.Directory, path)))
                    {
                        snapshot.Remove(path);
                    }
                }

                foreach (var path in FilesIn(request.Directory))
                {
                    snapshot[path] = File.ReadAllText(FullPath(request.Directory, path));
                }
            }

            foreach (var path in request.AlsoStage)
            {
                Stage(request.Directory, snapshot, Normalize(path));
            }

            var commit = Commit(request.Directory, parent.Id, snapshot);

            repository.Head = commit;
            Written.Add(new WrittenStepCommit(request, commit.Id));

            return Task.FromResult(commit.Id);
        }
    }

    public Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            "InMemoryStepCommits does not model RestoreAsync, which only a retry uses; use StepCommits over real git.");

    public Task RestoreFilesAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!_repositories.TryGetValue(Key(directory), out var repository)
                || !repository.Commits.TryGetValue(commit, out var found))
            {
                return Task.CompletedTask;
            }

            foreach (var path in paths)
            {
                if (!found.Snapshot.TryGetValue(Normalize(path), out var text))
                {
                    continue;
                }

                var full = FullPath(directory, path);

                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }

            return Task.CompletedTask;
        }
    }

    public Task PushOrThrowAsync(
        string directory,
        string branch,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            Pushed.Add(branch);
        }

        if (PushSucceeds)
        {
            return Task.CompletedTask;
        }

        throw new GitCommandException($"The working copy at {directory} has no remote to push to.");
    }

    public Task<bool> PushAsync(
        string directory,
        string branch,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            Pushed.Add(branch);
        }

        return Task.FromResult(PushSucceeds);
    }

    private string DirectoryOf(Run run)
    {
        if (run.Directory is { Length: > 0 } directory)
        {
            return directory;
        }

        lock (_gate)
        {
            return _repositories.Count == 1
                ? _repositories.Keys.Single()
                : throw new InvalidOperationException("The run names no working copy, and no single one is started.");
        }
    }

    private static void Stage(string directory, Dictionary<string, string> snapshot, string path)
    {
        var full = FullPath(directory, path);

        if (Directory.Exists(full))
        {
            foreach (var file in FilesIn(full))
            {
                var relative = $"{path.TrimEnd('/')}/{file}";

                snapshot[relative] = File.ReadAllText(FullPath(directory, relative));
            }

            return;
        }

        if (File.Exists(full))
        {
            snapshot[path] = File.ReadAllText(full);

            return;
        }

        foreach (var held in snapshot.Keys
            .Where(held => held == path || held.StartsWith(path.TrimEnd('/') + "/", StringComparison.Ordinal))
            .ToList())
        {
            snapshot.Remove(held);
        }
    }

    /// <summary>The paths that differ between a snapshot and the folder, leaving out the runs' bookkeeping.</summary>
    private static HashSet<string> Changes(
        string directory,
        IReadOnlyDictionary<string, string> snapshot,
        IReadOnlySet<string> current)
    {
        var changed = new HashSet<string>(StringComparer.Ordinal);

        foreach (var path in current)
        {
            if (IsBookkeeping(path))
            {
                continue;
            }

            if (!snapshot.TryGetValue(path, out var text)
                || File.ReadAllText(FullPath(directory, path)) != text)
            {
                changed.Add(path);
            }
        }

        foreach (var path in snapshot.Keys)
        {
            if (!IsBookkeeping(path) && !current.Contains(path))
            {
                changed.Add(path);
            }
        }

        return changed;
    }

    private static bool IsBookkeeping(string path) =>
        path == RunRecordFile.RunsFolder
        || path.StartsWith(RunRecordFile.RunsFolder + "/", StringComparison.Ordinal);

    private StoredCommit Commit(string directory, string? parent, Dictionary<string, string> snapshot)
    {
        var id = (++_next).ToString("x40");
        var commit = new StoredCommit(id, parent, snapshot);

        _repositories[Key(directory)].Commits[id] = commit;

        return commit;
    }

    private Repository RepositoryAt(string directory) =>
        _repositories.TryGetValue(Key(directory), out var repository)
            ? repository
            : throw new GitCommandException(
                $"fatal: not a git repository: {directory}", GitFailure.NotARepository);

    private static string Key(string directory) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));

    private static string Normalize(string path)
    {
        var normalized = path.Replace('\\', '/').Trim();

        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        return normalized.TrimStart('/');
    }

    private static string FullPath(string directory, string path) =>
        Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar));

    private static HashSet<string> FilesIn(string folder) =>
        Directory
            .EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);

    private sealed class Repository
    {
        public Dictionary<string, StoredCommit> Commits { get; } = new(StringComparer.Ordinal);

        public StoredCommit? Head { get; set; }
    }

    private sealed class StoredCommit(string id, string? parent, Dictionary<string, string> snapshot)
    {
        public string Id { get; } = id;

        public string? Parent { get; } = parent;

        public Dictionary<string, string> Snapshot { get; } = snapshot;
    }

    /// <summary>One request this store was given, and the commit it made.</summary>
    public sealed record WrittenStepCommit(StepCommitRequest Request, string Commit);
}
