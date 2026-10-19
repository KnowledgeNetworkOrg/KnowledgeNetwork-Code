using Dapper;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Runs.Storage;

/// <summary>
/// Removes a runs database this version will not read, doing the cleanup a person would otherwise do
/// by hand: the working copy of every run it lists, then the database and its side files.
/// </summary>
public interface IRunsDatabaseWipe
{
    /// <summary>
    /// What a wipe would do to the runs the file lists, without doing any of it. Read before asking,
    /// so the question can name the runs that may hold work and say what could not be read.
    /// </summary>
    Task<RunsDatabasePreview> PreviewAsync(
        string databasePath,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Releases the working copy of every run the database lists, then deletes the database and its
    /// <c>-wal</c> and <c>-shm</c> files. The instance lock file, settings, logs and the shared
    /// clones are never touched, and neither is any folder outside the workspace root's runs folder.
    /// </summary>
    Task<RunsDatabaseWipeResult> WipeAsync(
        string databasePath,
        CancellationToken cancellationToken = default);
}

/// <summary>One run a refused database lists, as much of it as is needed to release its working copy.</summary>
public sealed record RefusedRunWorkspace(
    string RunId,
    string CardTitle,
    string Repository,
    string Directory,
    string Branch,
    string BaseBranch,
    string BaseCommit);

/// <summary>What a wipe would do: the runs that may hold work, and what it could not read or will not touch.</summary>
public sealed record RunsDatabasePreview
{
    /// <summary>Runs whose working copy holds, or may hold, work that is not on GitHub.</summary>
    public required IReadOnlyList<RefusedRunWorkspace> PendingWork { get; init; }

    /// <summary>Runs whose working copy is outside the runs folder, which the wipe will not touch.</summary>
    public required IReadOnlyList<RefusedRunWorkspace> LeftInPlace { get; init; }

    /// <summary>
    /// Folders in the runs folder that no run in the file lists and that hold, or may hold, work not
    /// on GitHub. The wipe does not release them, but the clean-up that follows the start removes
    /// every folder there that no stored run owns, and with the store emptied that is all of them.
    /// </summary>
    public required IReadOnlyList<string> UnlistedWork { get; init; }

    /// <summary>
    /// False when the file's list of runs could not be read, in which case the wipe cannot name any
    /// run's working copy and relies on <see cref="UnlistedWork"/> to name what is at risk.
    /// </summary>
    public required bool RunsListed { get; init; }

    /// <summary>The folder the working copies are kept in, which is all the wipe will release from.</summary>
    public required string RunsFolder { get; init; }
}

/// <summary>What a wipe did: the working copies it released or could not, and the files it deleted or could not.</summary>
public sealed record RunsDatabaseWipeResult
{
    public required IReadOnlyList<RefusedRunWorkspace> Released { get; init; }

    /// <summary>Runs whose working copy would not release, and so is still on disk.</summary>
    public required IReadOnlyList<RefusedRunWorkspace> NotReleased { get; init; }

    /// <summary>Runs whose working copy is outside the runs folder, and so was not touched.</summary>
    public required IReadOnlyList<RefusedRunWorkspace> LeftInPlace { get; init; }

    /// <summary>Released runs whose working copy held, or may have held, work that was not on GitHub.</summary>
    public required IReadOnlyList<RefusedRunWorkspace> PendingWork { get; init; }

    public required IReadOnlyList<string> DeletedFiles { get; init; }

    /// <summary>Files that exist and would not delete, or the database, left alone because a side file would not go.</summary>
    public required IReadOnlyList<string> UndeletedFiles { get; init; }

    public required bool RunsListed { get; init; }
}

public sealed class RunsDatabaseWipe(
    IWorkspaceProvider workspaces,
    IGitRunner git,
    IOptions<WorkspaceOptions> options,
    ILogger<RunsDatabaseWipe> logger,
    TimeProvider? time = null) : IRunsDatabaseWipe
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<RunsDatabasePreview> PreviewAsync(
        string databasePath,
        CancellationToken cancellationToken = default)
    {
        var listing = ListedRuns(databasePath);
        var pending = new List<RefusedRunWorkspace>();
        var leftInPlace = new List<RefusedRunWorkspace>();

        foreach (var run in listing.Runs)
        {
            if (!IsInRunsFolder(run.Directory))
            {
                leftInPlace.Add(run);
            }
            else if (await HoldsWorkAsync(run, cancellationToken))
            {
                pending.Add(run);
            }
        }

        return new RunsDatabasePreview
        {
            PendingWork = pending,
            LeftInPlace = leftInPlace,
            UnlistedWork = await UnlistedWorkAsync(listing.Runs, cancellationToken),
            RunsListed = listing.Readable,
            RunsFolder = RunsFolder(),
        };
    }

    public async Task<RunsDatabaseWipeResult> WipeAsync(
        string databasePath,
        CancellationToken cancellationToken = default)
    {
        // Asked before anything is released: a working copy given back cannot be undone, so none
        // goes unless every file that has to follow it can.
        var blocked = FilesThatWillNotGo(databasePath);

        if (blocked.Count > 0)
        {
            return new RunsDatabaseWipeResult
            {
                Released = [],
                NotReleased = [],
                LeftInPlace = [],
                PendingWork = [],
                DeletedFiles = [],
                UndeletedFiles = blocked,
                RunsListed = true,
            };
        }

        var listing = ListedRuns(databasePath);
        var released = new List<RefusedRunWorkspace>();
        var notReleased = new List<RefusedRunWorkspace>();
        var leftInPlace = new List<RefusedRunWorkspace>();
        var pending = new List<RefusedRunWorkspace>();

        foreach (var run in listing.Runs)
        {
            if (!IsInRunsFolder(run.Directory))
            {
                // The path comes from a file this version cannot vouch for, and releasing falls back
                // to deleting the folder outright. Anything outside the runs folder — a shared
                // clone above all — is not this wipe's to remove.
                logger.LogWarning(
                    "The working copy {Directory} is outside {RunsFolder}, so the wipe left it alone",
                    run.Directory, RunsFolder());

                leftInPlace.Add(run);
                continue;
            }

            var holdsWork = await HoldsWorkAsync(run, cancellationToken);

            try
            {
                var workspace = workspaces.Rebuild(
                    run.Repository, run.Directory, run.Branch, run.BaseBranch, run.BaseCommit, _time.GetUtcNow());

                await workspaces.ReleaseAsync(workspace, cancellationToken);

                // Releasing only logs a folder it could not delete — an editor or antivirus holding a
                // file — and carries on, so the folder is looked at again rather than taken on trust.
                if (Directory.Exists(run.Directory))
                {
                    logger.LogWarning(
                        "The working copy at {Directory} is still on disk after being released", run.Directory);

                    notReleased.Add(run);
                    continue;
                }

                released.Add(run);

                if (holdsWork)
                {
                    pending.Add(run);
                }
            }
            catch (Exception ex) when (ex is WorkspaceException or GitCommandException or IOException or UnauthorizedAccessException)
            {
                // One working copy that will not go must never stop the database being cleared.
                logger.LogWarning(
                    ex, "The working copy at {Directory} could not be released while wiping the runs database", run.Directory);

                notReleased.Add(run);
            }
        }

        var (deleted, undeleted) = DeleteFiles(databasePath);

        return new RunsDatabaseWipeResult
        {
            Released = released,
            NotReleased = notReleased,
            LeftInPlace = leftInPlace,
            PendingWork = pending,
            DeletedFiles = deleted,
            UndeletedFiles = undeleted,
            RunsListed = listing.Readable,
        };
    }

    /// <summary>
    /// Whether a working copy holds changes git has not committed, or commits never pushed. Where git
    /// cannot say, the answer is yes: a copy that might hold work is named in the question, and a
    /// copy wrongly called empty is deleted unannounced.
    /// </summary>
    private async Task<bool> HoldsWorkAsync(RefusedRunWorkspace run, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(run.Directory))
        {
            return false;
        }

        try
        {
            var status = await git.TryRunAsync(
                run.Directory, ["status", "--porcelain"], cancellationToken: cancellationToken);

            if (!status.Succeeded || status.StandardOutput.Trim().Length > 0)
            {
                return true;
            }

            // The comparison below is against the run's own branch on GitHub, so it means nothing
            // for a copy somebody switched to another branch, or left on no branch at all.
            var checkedOut = await git.TryRunAsync(
                run.Directory, ["symbolic-ref", "--short", "HEAD"], cancellationToken: cancellationToken);

            if (!checkedOut.Succeeded
                || !string.Equals(checkedOut.StandardOutput.Trim(), run.Branch, StringComparison.Ordinal))
            {
                return true;
            }

            var tip = await git.TryRunAsync(
                run.Directory, ["rev-parse", "HEAD"], cancellationToken: cancellationToken);

            if (!tip.Succeeded)
            {
                return true;
            }

            // Every finished step is pushed, so the local tip normally runs ahead of where the run
            // started without that meaning anything is at risk. What matters is the branch's copy
            // on GitHub, which git keeps as refs/remotes/origin/<branch> in the shared clone.
            var published = await git.TryRunAsync(
                run.Directory,
                ["rev-parse", "--verify", "--quiet", $"refs/remotes/origin/{run.Branch}"],
                cancellationToken: cancellationToken);

            if (!published.Succeeded)
            {
                // No copy on GitHub at all: anything beyond the starting commit was never published.
                return !string.Equals(tip.StandardOutput.Trim(), run.BaseCommit, StringComparison.Ordinal);
            }

            var ahead = await git.TryRunAsync(
                run.Directory,
                ["rev-list", "--count", $"refs/remotes/origin/{run.Branch}..HEAD"],
                cancellationToken: cancellationToken);

            return !ahead.Succeeded || !int.TryParse(ahead.StandardOutput.Trim(), out var count) || count > 0;
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Could not tell whether the working copy at {Directory} holds work", run.Directory);
            return true;
        }
    }

    /// <summary>
    /// The folders directly inside the runs folder that no listed run owns and that hold, or may
    /// hold, work not on GitHub. The branch is unknown for these, so the question is asked of the
    /// folder alone: uncommitted changes, or commits that no remote branch has.
    /// </summary>
    private async Task<IReadOnlyList<string>> UnlistedWorkAsync(
        IReadOnlyList<RefusedRunWorkspace> listed,
        CancellationToken cancellationToken)
    {
        string[] folders;

        try
        {
            var runsFolder = RunsFolder();

            if (!Directory.Exists(runsFolder))
            {
                return [];
            }

            folders = Directory.GetDirectories(runsFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "The runs folder could not be listed before wiping the runs database");
            return [];
        }

        var owned = listed
            .Select(run => Normalized(run.Directory))
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var atRisk = new List<string>();

        foreach (var folder in folders)
        {
            if (!owned.Contains(Normalized(folder)!) && await HoldsUnlistedWorkAsync(folder, cancellationToken))
            {
                atRisk.Add(folder);
            }
        }

        return atRisk;
    }

    /// <summary>Whether a folder git knows nothing else about holds changes, or commits no remote branch has.</summary>
    private async Task<bool> HoldsUnlistedWorkAsync(string folder, CancellationToken cancellationToken)
    {
        try
        {
            var status = await git.TryRunAsync(
                folder, ["status", "--porcelain"], cancellationToken: cancellationToken);

            if (!status.Succeeded || status.StandardOutput.Trim().Length > 0)
            {
                return true;
            }

            var unpublished = await git.TryRunAsync(
                folder, ["rev-list", "--count", "HEAD", "--not", "--remotes"], cancellationToken: cancellationToken);

            return !unpublished.Succeeded
                || !int.TryParse(unpublished.StandardOutput.Trim(), out var count)
                || count > 0;
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Could not tell whether the folder {Folder} holds work", folder);
            return true;
        }
    }

    private static string? Normalized(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private string RunsFolder() => Path.GetFullPath(Path.Combine(options.Value.ResolveRoot(), "runs"));

    /// <summary>
    /// Whether <paramref name="directory"/> is one of the folders directly inside the runs folder,
    /// which is where the tool puts every working copy it makes.
    /// </summary>
    private bool IsInRunsFolder(string directory)
    {
        string parent;

        try
        {
            var full = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            parent = Path.GetDirectoryName(full) ?? "";
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        return string.Equals(
            parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            RunsFolder().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The runs the refused file lists, read directly rather than through the store, since the store
    /// is exactly what will not open it. A newer file's columns may not be there at all; then nothing
    /// is named, the list is marked unreadable so the person is told, and the wipe goes on the files
    /// alone.
    /// </summary>
    private (IReadOnlyList<RefusedRunWorkspace> Runs, bool Readable) ListedRuns(string databasePath)
    {
        if (!File.Exists(databasePath))
        {
            return ([], true);
        }

        try
        {
            using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());

            connection.Open();

            IReadOnlyList<RefusedRunWorkspace> runs = [.. connection.Query<RefusedRunWorkspace>(
                """
                SELECT Id AS RunId, CardTitle, Repository, Directory, Branch, BaseBranch, BaseCommit
                FROM Runs
                WHERE Directory IS NOT NULL AND Directory <> ''
                  AND Branch IS NOT NULL AND BaseBranch IS NOT NULL AND BaseCommit IS NOT NULL
                """)];

            return (runs, true);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The runs database's rows could not be read before wiping it");
            return ([], false);
        }
    }

    /// <summary>
    /// The files that exist but cannot be removed right now, from the first such file onward, so a
    /// side file that is held leaves the database in place too. A file is tried by opening it with
    /// nobody else allowed to share it, which fails exactly when something else — a database
    /// viewer, antivirus software, another copy of the tool — has it open.
    /// </summary>
    private List<string> FilesThatWillNotGo(string databasePath)
    {
        // The store's connections are pooled, so the pool has to let go before the files can be
        // tried or removed on Windows.
        SqliteConnection.ClearAllPools();

        var blocked = new List<string>();

        foreach (var file in RunsDatabaseLayout.FilesToDelete(databasePath))
        {
            if (!File.Exists(file))
            {
                continue;
            }

            if (blocked.Count > 0)
            {
                blocked.Add(file);
                continue;
            }

            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "{File} is in use, so the runs database cannot be wiped yet", file);
                blocked.Add(file);
            }
        }

        return blocked;
    }

    /// <summary>
    /// Deletes the side files and then the database, and says which would not go. If a side file
    /// stays, the database is left in place too, so the next start finds one consistent old file
    /// and refuses it again, rather than a fresh database beside an old log.
    /// </summary>
    private (List<string> Deleted, List<string> Undeleted) DeleteFiles(string databasePath)
    {
        // The store's connections are pooled, so the pool has to let go before its file can be
        // removed on Windows.
        SqliteConnection.ClearAllPools();

        var deleted = new List<string>();
        var undeleted = new List<string>();

        foreach (var file in RunsDatabaseLayout.FilesToDelete(databasePath))
        {
            if (!File.Exists(file))
            {
                continue;
            }

            if (undeleted.Count > 0)
            {
                undeleted.Add(file);
                continue;
            }

            try
            {
                File.Delete(file);
                deleted.Add(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Could not delete {File} while wiping the runs database", file);
                undeleted.Add(file);
            }
        }

        return (deleted, undeleted);
    }
}
