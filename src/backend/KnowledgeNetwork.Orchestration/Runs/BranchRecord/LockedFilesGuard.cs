using KnowledgeNetwork.Orchestration.Git;

namespace KnowledgeNetwork.Orchestration.Runs.BranchRecord;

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
    /// since its last commit, judged by the list as that commit has it.
    /// </summary>
    /// <remarks>
    /// Files a base merge in progress brings in cleanly are not the agent's change, so a Resolve is
    /// judged only on what it changed beyond them: a file left in conflict, which the agent wrote,
    /// and one it changed after git merged it, are judged like any other. The run's own bookkeeping
    /// is never a change.
    /// </remarks>
    /// <param name="card">The card's title and words.</param>
    Task<IReadOnlyList<string>> HeldAsync(string directory, string card, CancellationToken cancellationToken = default);

    /// <summary>The files a step's commit held, as its <see cref="LockedFilesGuard.Trailer"/> trailers name them.</summary>
    Task<IReadOnlyList<string>> HeldByAsync(string directory, string commit, CancellationToken cancellationToken = default);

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
        string card,
        CancellationToken cancellationToken = default)
    {
        var list = await git.TryRunAsync(
            directory, ["show", $"HEAD:{LockedFiles.ListPath}"], cancellationToken: cancellationToken);

        var locked = list.Succeeded ? LockedFiles.Parse(list.StandardOutput) : LockedFiles.None;

        var status = await git.RunAsync(
            directory,
            ["status", "--porcelain=v1", "-z", "--untracked-files=all", "--", .. ExceptRunRecords],
            cancellationToken: cancellationToken);

        var changed = EntriesOf(status.StandardOutput);

        // The list as the last commit has it decides, and a change to the list is itself held: one
        // that adds the file shows up here though the commit had no list to lock it.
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
