using System.Text.Json;
using System.Text.Json.Serialization;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>What GitHub last answered about one project's shared file.</summary>
public enum SharedFileAnswer
{
    /// <summary>GitHub has not answered. A record in this state is not a copy.</summary>
    None,
    Text,
    NoFile,
    Unreadable,
    BranchGone,
}

/// <summary>
/// What was last read from GitHub for one checkout and one pick, kept so a start without a network
/// still has the boards it last read.
/// </summary>
public sealed record SharedFileCopy
{
    public required string Path { get; init; }

    /// <summary>The picked branch, or null when this copy follows the repository's default branch.</summary>
    public string? Picked { get; init; }

    public required string Repository { get; init; }

    public string? Branch { get; init; }

    public string? DefaultBranch { get; init; }

    public string? Commit { get; init; }

    public SharedFileAnswer Answer { get; init; }

    public string? Text { get; init; }

    /// <summary>
    /// The last text this pick gave. It stays through later answers so a project whose branch is
    /// gone can still be matched to the board it named, and nothing else is ever taken from it.
    /// </summary>
    public string? EarlierText { get; init; }

    public DateTimeOffset? ReadAt { get; init; }

    public DateTimeOffset? TriedAt { get; init; }

    public string? Failure { get; init; }

    public bool FailureNotFound { get; init; }
}

/// <summary>The copies, held in memory behind a lock and kept on disk in <c>shared-file-copies.json</c>.</summary>
/// <remarks>
/// It knows nothing about projects, so it can be built before <see cref="ListedProjects"/>. Reading
/// only: it never writes to GitHub, never touches a pick, and starts or stops nothing.
/// </remarks>
public sealed class SharedFileCopies
{
    private const int Version = 1;
    private const string SharedFilePath = ".kncode/settings.json";

    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IRepositoryFiles _files;
    private readonly DataFolder _data;
    private readonly TimeProvider _time;
    private readonly ILogger<SharedFileCopies> _logger;
    private readonly object _gate = new();
    private readonly Dictionary<string, SharedFileCopy> _copies = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<SharedFileCopy>> _underWay = new(StringComparer.Ordinal);

    public SharedFileCopies(
        IRepositoryFiles files,
        DataFolder data,
        TimeProvider time,
        ILogger<SharedFileCopies> logger)
    {
        _files = files;
        _data = data;
        _time = time;
        _logger = logger;

        Load();
    }

    /// <summary>The sentence every refusal for a missing branch uses, word for word.</summary>
    public static string MissingBranchSentence(string branch, string repository) =>
        $"{branch} is not a branch of {repository} on GitHub. Pick another branch.";

    /// <summary>The copy for this checkout and pick, or null when GitHub has not answered.</summary>
    public SharedFileCopy? Find(string path, string? picked)
    {
        lock (_gate)
        {
            return _copies.TryGetValue(Key(path, picked), out var copy)
                   && copy.Answer != SharedFileAnswer.None
                ? copy
                : null;
        }
    }

    /// <summary>The record for this checkout and pick, even when GitHub has not answered yet.</summary>
    public SharedFileCopy? FindAny(string path, string? picked)
    {
        lock (_gate)
        {
            return _copies.GetValueOrDefault(Key(path, picked));
        }
    }

    /// <summary>Whether a read for this checkout and pick is running now.</summary>
    public bool UnderWay(string path, string? picked)
    {
        lock (_gate)
        {
            return _underWay.ContainsKey(Key(path, picked));
        }
    }

    /// <summary>A task that completes when no read is running, so a test waits on the work and not on the clock.</summary>
    public Task ReadsUnderWay
    {
        get
        {
            lock (_gate)
            {
                return Task.WhenAll(_underWay.Values.ToArray());
            }
        }
    }

    /// <summary>Drops every copy for a checkout and pick no project has.</summary>
    public void KeepOnly(IEnumerable<(string Path, string? Picked)> kept)
    {
        var keys = kept.Select(one => Key(one.Path, one.Picked)).ToHashSet(StringComparer.Ordinal);

        lock (_gate)
        {
            var removed = _copies.Keys.Where(key => !keys.Contains(key)).ToList();

            if (removed.Count == 0)
            {
                return;
            }

            foreach (var key in removed)
            {
                _copies.Remove(key);
            }

            WriteLocked();
        }
    }

    /// <summary>
    /// Reads this checkout and pick from GitHub now and waits. Never throws for a GitHub failure: it
    /// records the sentence and keeps the answer it had.
    /// </summary>
    public async Task<SharedFileCopy> ReadAsync(
        string path,
        string repository,
        string? picked,
        CancellationToken cancellationToken = default)
    {
        var key = Key(path, picked);
        TaskCompletionSource<SharedFileCopy>? owned = null;
        Task<SharedFileCopy> waiting;

        lock (_gate)
        {
            if (!_underWay.TryGetValue(key, out waiting!))
            {
                owned = new TaskCompletionSource<SharedFileCopy>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                waiting = owned.Task;
                _underWay[key] = waiting;
            }
        }

        if (owned is not null)
        {
            _ = FinishAsync(owned, path, repository, picked, key);
        }

        // The read is shared by everyone waiting on it, so one caller giving up only stops that
        // caller's wait. A read cut short would be recorded as a failure and put off the next one.
        return await waiting.WaitAsync(cancellationToken);
    }

    private async Task FinishAsync(
        TaskCompletionSource<SharedFileCopy> owned,
        string path,
        string repository,
        string? picked,
        string key)
    {
        SharedFileCopy? copy = null;
        Exception? failure = null;

        try
        {
            copy = await ReadNowAsync(path, repository, picked, key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        // Ended before anyone waiting is told, so nobody told sees it as still under way.
        lock (_gate)
        {
            _underWay.Remove(key);
        }

        if (failure is null)
        {
            owned.SetResult(copy!);
        }
        else
        {
            owned.SetException(failure);
        }
    }

    /// <summary>
    /// Starts a read without waiting, when the last try was more than five minutes ago and none is
    /// under way. Nothing it does can throw to its caller.
    /// </summary>
    public void ReadInBackground(string path, string repository, string? picked)
    {
        var key = Key(path, picked);

        lock (_gate)
        {
            if (_underWay.ContainsKey(key))
            {
                return;
            }

            if (_copies.TryGetValue(key, out var copy)
                && copy.TriedAt is { } tried
                && _time.GetUtcNow() - tried < StaleAfter)
            {
                return;
            }
        }

        _ = ReadAsync(path, repository, picked);
    }

    private async Task<SharedFileCopy> ReadNowAsync(
        string path,
        string repository,
        string? picked,
        string key,
        CancellationToken cancellationToken)
    {
        var old = FindRaw(key);
        var now = _time.GetUtcNow();

        SharedFileCopy Failed(string reason, bool notFound) =>
            (old ?? Blank(path, repository, picked)) with
            {
                Path = path,
                Repository = repository,
                Picked = picked,
                TriedAt = now,
                Failure = reason,
                FailureNotFound = notFound,
            };

        RepositoryHead head;

        try
        {
            head = await _files.HeadAsync(repository, picked, cancellationToken);
        }
        catch (GitHubCliException ex)
        {
            var copy = Failed(ex.Message, ex.NotFound);
            Store(key, copy);

            return copy;
        }
        catch (Exception ex)
        {
            var copy = Failed(ex.Message, notFound: false);
            Store(key, copy);

            return copy;
        }

        if (head.Commit is null)
        {
            var copy = (old ?? Blank(path, repository, picked)) with
            {
                Path = path,
                Repository = repository,
                Picked = picked,
                Branch = picked ?? head.DefaultBranch,
                DefaultBranch = head.DefaultBranch,
                Commit = null,
                Text = null,
                TriedAt = now,
                ReadAt = now,
                Failure = null,
                FailureNotFound = false,
                Answer = picked is null ? SharedFileAnswer.NoFile : SharedFileAnswer.BranchGone,
            };

            Store(key, copy);

            return copy;
        }

        var reused = old is not null
                     && old.Commit == head.Commit
                     && old.Text is not null
                     && old.Answer == SharedFileAnswer.Text;

        // A pick of the default branch is the same copy as following it, so it is also stored that
        // way and a save that drops it leaves the view reading what it already read.
        var effective = picked is not null
                        && string.Equals(picked, head.DefaultBranch, StringComparison.Ordinal)
            ? null
            : picked;
        var storeKey = Key(path, effective);

        if (reused)
        {
            var copy = old! with
            {
                Repository = repository,
                Picked = effective,
                Branch = effective ?? head.DefaultBranch,
                DefaultBranch = head.DefaultBranch,
                Commit = head.Commit,
                TriedAt = now,
                ReadAt = now,
                Failure = null,
                FailureNotFound = false,
            };

            StoreBoth(key, storeKey, copy, picked);

            return copy;
        }

        RepositoryFile? file;

        try
        {
            file = await _files.FileAsync(repository, head.Commit, SharedFilePath, cancellationToken);
        }
        catch (GitHubCliException ex)
        {
            var copy = Failed(ex.Message, ex.NotFound);
            Store(key, copy);

            return copy;
        }
        catch (Exception ex)
        {
            var copy = Failed(ex.Message, notFound: false);
            Store(key, copy);

            return copy;
        }

        var answered = (old ?? Blank(path, repository, effective)) with
        {
            Path = path,
            Repository = repository,
            Picked = effective,
            Branch = effective ?? head.DefaultBranch,
            DefaultBranch = head.DefaultBranch,
            Commit = head.Commit,
            TriedAt = now,
            ReadAt = now,
            Failure = null,
            FailureNotFound = false,
        };

        answered = file switch
        {
            null => answered with { Answer = SharedFileAnswer.NoFile, Text = null },
            { Unreadable: true } => answered with { Answer = SharedFileAnswer.Unreadable, Text = null },
            _ => answered with
            {
                Answer = SharedFileAnswer.Text,
                Text = file.Text,
                EarlierText = file.Text,
            },
        };

        StoreBoth(key, storeKey, answered, picked);

        return answered;
    }

    /// <summary>
    /// Stores the copy under the pick it was read for, and also as following the default branch
    /// when the pick names it: the pick still finds its copy, and a save that drops the pick finds
    /// the same one.
    /// </summary>
    private void StoreBoth(string key, string storeKey, SharedFileCopy copy, string? picked)
    {
        lock (_gate)
        {
            _copies[key] = copy with { Picked = picked };

            if (storeKey != key)
            {
                _copies[storeKey] = copy with { Picked = null };
            }

            WriteLocked();
        }
    }

    private SharedFileCopy? FindRaw(string key)
    {
        lock (_gate)
        {
            return _copies.GetValueOrDefault(key);
        }
    }

    private void Store(string key, SharedFileCopy copy)
    {
        lock (_gate)
        {
            _copies[key] = copy;
            WriteLocked();
        }
    }

    private void WriteLocked()
    {
        try
        {
            Directory.CreateDirectory(_data.Path);

            var temporary = _data.SharedFileCopies + ".writing";
            var json = JsonSerializer.Serialize(
                new CopiesFile(Version, [.. _copies.Values]), Format);

            File.WriteAllText(temporary, json);
            File.Move(temporary, _data.SharedFileCopies, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not write the shared-file copies to {Path}.", _data.SharedFileCopies);
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_data.SharedFileCopies))
            {
                return;
            }

            var stored = JsonSerializer.Deserialize<CopiesFile>(
                File.ReadAllText(_data.SharedFileCopies), Format);

            if (stored?.Copies is null || stored.Version != Version)
            {
                return;
            }

            foreach (var copy in stored.Copies)
            {
                if (!string.IsNullOrWhiteSpace(copy?.Path) && copy.Repository is not null)
                {
                    _copies[Key(copy.Path, copy.Picked)] = copy;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or ArgumentException or NotSupportedException)
        {
            // A file that cannot be read counts as no copies, never as some of them.
            _copies.Clear();
            _logger.LogWarning(ex, "The shared-file copies at {Path} could not be read.", _data.SharedFileCopies);
        }
    }

    private static SharedFileCopy Blank(string path, string repository, string? picked) => new()
    {
        Path = path,
        Repository = repository,
        Picked = picked,
        Answer = SharedFileAnswer.None,
    };

    private static string Key(string path, string? picked) =>
        System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path)).ToLowerInvariant()
        + "\n"
        + (picked ?? "\0");

    private sealed record CopiesFile(int Version, List<SharedFileCopy> Copies);
}
