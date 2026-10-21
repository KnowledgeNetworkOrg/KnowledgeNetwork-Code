using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Runs.BranchRecord;

/// <summary>
/// A locked file's allowed version, named by git's identifier for its exact bytes, and whether the
/// last Allow no longer applies.
/// </summary>
/// <remarks>
/// Never the file's text: text read through a decoder loses a byte-order mark and swaps bytes that
/// are not UTF-8 for replacement characters, so two different files could compare as the same.
/// A missing <see cref="ObjectId"/> means the file is allowed to be absent.
/// </remarks>
public sealed record AllowedVersion(string? ObjectId, bool EarlierAllowNoLongerApplies)
{
    /// <summary>
    /// A commit that has the file exactly as the allowed version, which a drop restores from; null
    /// for a version the tool merged, which no commit has.
    /// </summary>
    public string? Revision { get; init; }
}

/// <summary>
/// Holds a step's changes to locked files for a person: finds them before the step's commit, reads
/// them back off it, and puts them back when the person drops them (ADR-010, addendum of
/// 2026-10-13).
/// </summary>
/// <remarks>
/// Deterministic code over git, so it holds whatever the agent and whichever agent: a file written
/// through the shell is held the same as one written through an edit tool.
/// </remarks>
public interface ILockedFilesGuard
{
    /// <summary>
    /// The files about to be committed that a person must allow: what the working copy changed
    /// since its last commit, judged by the list as the allowed version has it.
    /// </summary>
    /// <remarks>
    /// Files a base merge in progress brings in cleanly are not the agent's change, so a Resolve is
    /// judged only on what it changed beyond them: a file left in conflict, which the agent wrote,
    /// and one it changed after git merged it, are judged like any other. The run's own bookkeeping
    /// is never a change.
    /// </remarks>
    /// <param name="card">The card's title and words.</param>
    Task<IReadOnlyList<string>> HeldAsync(
        string directory,
        Run run,
        string card,
        CancellationToken cancellationToken = default);

    /// <summary>The files a step's commit held, as its <see cref="LockedFilesGuard.Trailer"/> trailers name them.</summary>
    Task<IReadOnlyList<string>> HeldByAsync(string directory, string commit, CancellationToken cancellationToken = default);

    /// <summary>
    /// A locked file's allowed version: the base as the run last merged it, with the changes the
    /// person last Allowed applied, or the base's own version when those changes no longer apply.
    /// </summary>
    Task<AllowedVersion> AllowedVersionAsync(
        string directory,
        Run run,
        string path,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The locked files whose bytes at <c>HEAD</c> differ from their allowed version, whoever
    /// changed them.
    /// </summary>
    Task<IReadOnlyList<string>> UnallowedAsync(
        string directory,
        Run run,
        string card,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts each path's allowed version into the working copy and the index byte for byte,
    /// removing a file whose allowed version is absent.
    /// </summary>
    Task RestoreAllowedAsync(
        string directory,
        Run run,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts the files back as a revision has them, in the working copy and the index, so the next
    /// commit records it. A file the revision does not have is removed.
    /// </summary>
    /// <param name="revision">
    /// For a drop, the held commit's first parent (<c>&lt;commit&gt;^1</c>): the branch before the
    /// step, a Resolve's merge included. <c>HEAD</c> undoes a drop that was not committed.
    /// </param>
    Task PutBackAsync(
        string directory,
        string revision,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default);
}

public sealed class LockedFilesGuard(IGitRunner git) : ILockedFilesGuard
{
    /// <summary>The trailer a step's commit names each held file in, one per file.</summary>
    public const string Trailer = "Held";

    /// <summary>The run's own record and words, which are bookkeeping; the list itself is not.</summary>
    private static readonly string[] ExceptRunRecords = [".", $":(exclude){RunRecordFile.Folder}/runs"];

    public async Task<IReadOnlyList<string>> HeldAsync(
        string directory,
        Run run,
        string card,
        CancellationToken cancellationToken = default)
    {
        // A held edit to the list unlocks nothing: the list is read as the allowed version has it.
        var allowedList = await AllowedVersionAsync(directory, run, LockedFiles.ListPath, cancellationToken);

        var locked = await TextOfAsync(directory, allowedList, cancellationToken) is { } text
            ? LockedFiles.Parse(text)
            : LockedFiles.None;

        var status = await git.RunAsync(
            directory,
            ["status", "--porcelain=v1", "-z", "--untracked-files=all", "--", .. ExceptRunRecords],
            cancellationToken: cancellationToken);

        var changed = EntriesOf(status.StandardOutput);

        // The list as the allowed version has it decides, and a change to the list is itself held: a
        // held edit to it unlocks nothing for the steps after it.
        if (locked.IsEmpty && !changed.Any(entry => entry.Path == LockedFiles.ListPath))
        {
            return [];
        }

        // Without renames, both sides of a file the base moved are named, as git status names them.
        var merging = await git.TryRunAsync(
            directory,
            ["diff", "--name-only", "-z", "--no-renames", "HEAD...MERGE_HEAD"],
            cancellationToken: cancellationToken);

        var fromBase = merging.Succeeded
            ? merging.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal)
            : [];

        var agents = changed
            .Where(entry => !(fromBase.Contains(entry.Path) && entry.MergedCleanly))
            .Select(entry => entry.Path);

        return locked.Held(agents, card);
    }

    public async Task<IReadOnlyList<string>> HeldByAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default)
    {
        var result = await git.TryRunAsync(
            directory,
            ["log", "-1", $"--format=%(trailers:key={Trailer},valueonly)", commit],
            cancellationToken: cancellationToken);

        return result.Succeeded
            ? result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
    }

    public async Task<AllowedVersion> AllowedVersionAsync(
        string directory,
        Run run,
        string path,
        CancellationToken cancellationToken = default)
    {
        var baseRevision = await BaseAsLastMergedAsync(directory, run, "HEAD", cancellationToken);
        var baseId = await ObjectIdAsync(directory, baseRevision, path, cancellationToken);
        var asBase = new AllowedVersion(baseId, false) { Revision = baseId is null ? null : baseRevision };
        var asBaseAllowLapsed = asBase with { EarlierAllowNoLongerApplies = true };

        if (await LastAllowAsync(directory, run, path, cancellationToken) is not { } allow)
        {
            return asBase;
        }

        var allowedId = await ObjectIdAsync(directory, allow.Commit!, path, cancellationToken);
        var allowBase = await BaseAsLastMergedAsync(directory, run, allow.Commit!, cancellationToken);
        var allowBaseId = await ObjectIdAsync(directory, allowBase, path, cancellationToken);

        if (allowedId == allowBaseId)
        {
            return asBase;
        }

        if (allowBaseId is null)
        {
            if (baseId is null)
            {
                return new AllowedVersion(allowedId, false) { Revision = allow.Commit };
            }

            return allowedId is null ? asBase : asBaseAllowLapsed;
        }

        if (allowedId is null)
        {
            return baseId is null || baseId == allowBaseId
                ? new AllowedVersion(null, false)
                : asBaseAllowLapsed;
        }

        if (baseId is null)
        {
            return new AllowedVersion(null, true);
        }

        // The base has not changed the file since the Allow, so the file is exactly as the Allow's
        // commit has it; a merge would decode bytes that need not be text at all.
        if (baseId == allowBaseId)
        {
            return new AllowedVersion(allowedId, false) { Revision = allow.Commit };
        }

        return await MergeAsync(directory, allowedId, allowBaseId, baseId, cancellationToken) is { } merged
            ? new AllowedVersion(merged, false)
            : asBaseAllowLapsed;
    }

    public async Task<IReadOnlyList<string>> UnallowedAsync(
        string directory,
        Run run,
        string card,
        CancellationToken cancellationToken = default)
    {
        var baseRevision = await BaseAsLastMergedAsync(directory, run, "HEAD", cancellationToken);

        // Run, not try: a diff git cannot make is a check that cannot run, which stops the run at
        // Land. Read as "nothing changed", it would publish a locked file the person never allowed.
        var diff = await git.RunAsync(
            directory,
            ["diff", "--name-only", "-z", "--no-renames", baseRevision, "HEAD"],
            cancellationToken: cancellationToken);

        var changed = diff.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);

        var allowedListVersion = await AllowedVersionAsync(
            directory, run, LockedFiles.ListPath, cancellationToken);
        var list = await TextOfAsync(directory, allowedListVersion, cancellationToken) is { } text
            ? LockedFiles.Parse(text)
            : LockedFiles.None;

        var candidates = changed
            .Concat(await AllowedPathsAsync(directory, run, cancellationToken))
            .Distinct(StringComparer.Ordinal);

        var held = new List<string>();

        foreach (var path in candidates)
        {
            if (list.Held([path], card).Count == 0)
            {
                continue;
            }

            var allowed = await AllowedVersionAsync(directory, run, path, cancellationToken);
            var atHead = await ObjectIdAsync(directory, "HEAD", path, cancellationToken);

            // Git's identifiers for the exact bytes: equal only when the files are the same.
            if (!string.Equals(atHead, allowed.ObjectId, StringComparison.Ordinal))
            {
                held.Add(path);
            }
        }

        return held;
    }

    public async Task RestoreAllowedAsync(
        string directory,
        Run run,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        var removed = new List<string>();

        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            var allowed = await AllowedVersionAsync(directory, run, path, cancellationToken);

            if (allowed.Revision is { } revision)
            {
                // Git copies the bytes itself, as a drop always did, so no decoder is ever between
                // the file and its allowed version.
                await git.RunAsync(
                    directory,
                    ["--literal-pathspecs", "restore", $"--source={revision}", "--staged", "--worktree", "--", path],
                    cancellationToken: cancellationToken);
            }
            else if (allowed.ObjectId is { } objectId)
            {
                // A merged version no commit has: put its object in the index, then check it out.
                // The mode is the ordinary file's; locked files are documents and settings.
                await git.RunAsync(
                    directory,
                    ["update-index", "--add", "--cacheinfo", $"100644,{objectId},{path}"],
                    cancellationToken: cancellationToken);
                await git.RunAsync(
                    directory,
                    ["checkout-index", "--force", "--", path],
                    cancellationToken: cancellationToken);
            }
            else
            {
                var onDisk = GitPaths.OnDisk(directory, path);

                if (File.Exists(onDisk))
                {
                    File.Delete(onDisk);
                }

                removed.Add(path);
            }
        }

        if (removed.Count > 0)
        {
            await git.RunAsync(
                directory,
                ["--literal-pathspecs", "rm", "--cached", "--ignore-unmatch", "--quiet", "--", .. removed],
                cancellationToken: cancellationToken);
        }
    }

    public async Task PutBackAsync(
        string directory,
        string revision,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        if (paths.Count == 0)
        {
            return;
        }

        // Without --overlay, a file the revision does not have is removed rather than left behind;
        // literal, so a path with a wildcard in its name names only itself.
        await git.RunAsync(
            directory,
            ["--literal-pathspecs", "restore", $"--source={revision}", "--staged", "--worktree", "--", .. paths],
            cancellationToken: cancellationToken);
    }

    /// <summary>The base the run last merged in, or the starting commit when git cannot say.</summary>
    private async Task<string> BaseAsLastMergedAsync(
        string directory,
        Run run,
        string revision,
        CancellationToken cancellationToken)
    {
        if (run.BaseBranch is { Length: > 0 } baseBranch)
        {
            var merged = await git.TryRunAsync(
                directory,
                ["merge-base", revision, $"origin/{baseBranch}"],
                cancellationToken: cancellationToken);

            if (merged.Succeeded && merged.StandardOutput.Trim() is { Length: > 0 } found)
            {
                return found;
            }
        }

        return run.BaseCommit is { Length: > 0 } baseCommit ? baseCommit : revision;
    }

    /// <summary>
    /// Git's identifier for the exact bytes of a path at a revision, or null when the revision lacks
    /// it.
    /// </summary>
    /// <remarks>
    /// Listing the tree answers "absent" with an empty list and a revision git cannot read with a
    /// failure, which <c>rev-parse --quiet</c> would not tell apart: both exit 1 without a word. A
    /// failure is thrown, so a base git cannot find never reads as "the file is absent".
    /// </remarks>
    private async Task<string?> ObjectIdAsync(
        string directory,
        string revision,
        string path,
        CancellationToken cancellationToken)
    {
        var listing = await git.RunAsync(
            directory,
            ["ls-tree", "-z", "--full-tree", revision, "--", path],
            cancellationToken: cancellationToken);

        foreach (var entry in listing.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            // "<mode> <type> <object>" then a tab and the path, exactly as asked for.
            var tab = entry.IndexOf('\t');

            if (tab > 0
                && string.Equals(entry[(tab + 1)..], path, StringComparison.Ordinal)
                && entry[..tab].Split(' ') is [_, _, { Length: > 0 } id])
            {
                return id;
            }
        }

        return null;
    }

    /// <summary>
    /// The text of an allowed version, for the one file the tool itself must read as text: the list.
    /// </summary>
    private async Task<string?> TextOfAsync(
        string directory,
        AllowedVersion version,
        CancellationToken cancellationToken)
    {
        if (version.ObjectId is not { } objectId)
        {
            return null;
        }

        // The object is one git just named, so failing to read it is an error, not "no list".
        var result = await git.RunAsync(
            directory,
            ["cat-file", "blob", objectId],
            cancellationToken: cancellationToken);

        return result.StandardOutput;
    }

    /// <summary>The last locked-files decision answered Allow that named a path.</summary>
    private async Task<RunStep?> LastAllowAsync(
        string directory,
        Run run,
        string path,
        CancellationToken cancellationToken)
    {
        RunStep? last = null;

        for (var position = 0; position < run.Steps.Count; position++)
        {
            var step = run.Steps[position];

            if (step.Origin != RunStepOrigin.LockedFiles
                || step.Decision != DecideAnswer.Allow
                || step.Commit is not { Length: > 0 })
            {
                continue;
            }

            var files = await HeldFilesOfAsync(directory, run, position, cancellationToken);

            if (files.Contains(path, StringComparer.Ordinal))
            {
                last = step;
            }
        }

        return last;
    }

    /// <summary>Every path an Allow named.</summary>
    private async Task<IReadOnlyList<string>> AllowedPathsAsync(
        string directory,
        Run run,
        CancellationToken cancellationToken)
    {
        var paths = new List<string>();

        for (var position = 0; position < run.Steps.Count; position++)
        {
            var step = run.Steps[position];

            if (step.Origin == RunStepOrigin.LockedFiles && step.Decision == DecideAnswer.Allow)
            {
                paths.AddRange(await HeldFilesOfAsync(directory, run, position, cancellationToken));
            }
        }

        return paths.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>A decision's stored files, or the step before it for a decision stored before they were.</summary>
    private async Task<IReadOnlyList<string>> HeldFilesOfAsync(
        string directory,
        Run run,
        int position,
        CancellationToken cancellationToken)
    {
        var step = run.Steps[position];

        if (step.HeldFiles is { } stored)
        {
            return stored;
        }

        return position > 0 && run.Steps[position - 1].Commit is { Length: > 0 } commit
            ? await HeldByAsync(directory, commit, cancellationToken)
            : [];
    }

    /// <summary>
    /// Applies the Allowed change to the newer base with a three-way merge and returns the merged
    /// file's object id, or null when the change does not apply cleanly.
    /// </summary>
    /// <remarks>
    /// The merge needs text, so each side is written out and hashed again: a side that does not come
    /// back as the very same object (a byte-order mark, bytes that are not UTF-8) is not merged, and
    /// the Allow is reported as no longer applying rather than applied to a mangled copy.
    /// </remarks>
    private async Task<string?> MergeAsync(
        string directory,
        string allowedId,
        string allowedOverId,
        string newerBaseId,
        CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"kn-merge-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);

        try
        {
            var current = Path.Combine(folder, "current");
            var basis = Path.Combine(folder, "base");
            var other = Path.Combine(folder, "other");

            foreach (var (file, objectId) in new[] { (current, allowedId), (basis, allowedOverId), (other, newerBaseId) })
            {
                var blob = await git.RunAsync(
                    directory, ["cat-file", "blob", objectId], cancellationToken: cancellationToken);

                await File.WriteAllTextAsync(file, blob.StandardOutput, cancellationToken);

                if (await HashedAsync(directory, file, write: false, cancellationToken) != objectId)
                {
                    return null;
                }
            }

            var result = await git.TryRunAsync(
                directory,
                ["merge-file", "--stdout", current, basis, other],
                cancellationToken: cancellationToken);

            if (result.ExitCode != 0)
            {
                return null;
            }

            var merged = Path.Combine(folder, "merged");

            await File.WriteAllTextAsync(merged, result.StandardOutput, cancellationToken);

            return await HashedAsync(directory, merged, write: true, cancellationToken);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (DiskErrors.Includes(ex))
            {
            }
        }
    }

    /// <summary>Git's identifier for a file's bytes as they are, stored in the repository when asked.</summary>
    private async Task<string> HashedAsync(
        string directory,
        string file,
        bool write,
        CancellationToken cancellationToken)
    {
        string[] arguments = write
            ? ["hash-object", "-w", "--no-filters", file]
            : ["hash-object", "--no-filters", file];

        return (await git.RunAsync(directory, arguments, cancellationToken: cancellationToken)).StandardOutput.Trim();
    }

    /// <summary>
    /// A path <c>git status</c> names, and whether git staged it with nothing changed since: true of a
    /// file a merge brought in cleanly, false of one left in conflict or written after.
    /// </summary>
    private sealed record StatusEntry(string Path, bool MergedCleanly);

    /// <summary>The paths <c>git status --porcelain -z</c> names: both sides of a rename or copy.</summary>
    private static List<StatusEntry> EntriesOf(string status)
    {
        var paths = new List<StatusEntry>();
        var entries = status.Split('\0');

        for (var at = 0; at < entries.Length; at++)
        {
            var entry = entries[at];

            if (entry.Length < 4)
            {
                continue;
            }

            var mergedCleanly = entry[1] == ' ' && !Unmerged(entry[0], entry[1]);

            paths.Add(new StatusEntry(entry[3..], mergedCleanly));

            // A rename or a copy is followed by the path it came from, as an entry of its own.
            if (entry[0] is 'R' or 'C' && at + 1 < entries.Length)
            {
                paths.Add(new StatusEntry(entries[++at], mergedCleanly));
            }
        }

        return paths;
    }

    /// <summary>The status pairs git gives a file left in conflict: DD, AU, UD, UA, DU, AA, UU.</summary>
    private static bool Unmerged(char index, char worktree) =>
        index == 'U' || worktree == 'U' || (index, worktree) is ('A', 'A') or ('D', 'D');
}
