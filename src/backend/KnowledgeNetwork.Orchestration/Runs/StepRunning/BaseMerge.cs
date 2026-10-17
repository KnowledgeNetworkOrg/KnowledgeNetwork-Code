using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs.StepRunning;

/// <summary>
/// Tries and performs the merge of the base branch into a run's working copy.
/// </summary>
/// <remarks>
/// A local merge rather than GitHub's <c>mergeable</c> field, because that field is computed in the
/// background and can still read "unknown" when asked. Git on the machine answers at once, and the
/// same way every time. The agent never performs any of this: the merge is git's, and git is the
/// tool's.
/// </remarks>
public interface IBaseMerge
{
    /// <summary>
    /// Merges the base branch in without committing, lists what conflicts, and undoes the merge.
    /// </summary>
    /// <remarks>
    /// Leaves the working copy and <c>HEAD</c> exactly as they were found, whether or not the merge
    /// conflicted.
    /// </remarks>
    /// <returns>The conflicted files, empty when the merge is clean or there is nothing to merge.</returns>
    /// <exception cref="GitCommandException">The base branch could not be fetched.</exception>
    Task<IReadOnlyList<string>> TrialAsync(Run run, CancellationToken cancellationToken = default);

    /// <summary>
    /// Merges the base branch in and leaves the merge open, so the conflicted files hold their
    /// markers and everything else is staged.
    /// </summary>
    /// <remarks>Closes any merge left open first, so the step always starts from the same place.</remarks>
    /// <returns>The conflicted files, empty when the base merges cleanly.</returns>
    /// <exception cref="GitCommandException">
    /// The base branch could not be fetched, or git refused to start the merge at all.
    /// </exception>
    Task<IReadOnlyList<string>> StartAsync(Run run, CancellationToken cancellationToken = default);

    /// <summary>Undoes a merge left open, leaving the working copy as it was before it.</summary>
    Task AbortAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Closes any merge left open, without committing it, so the next commit is not a merge.
    /// </summary>
    /// <remarks>Does nothing when no merge is open.</remarks>
    Task CloseAnyAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// The files among these that still hold an unresolved conflict marker.
    /// </summary>
    /// <remarks>
    /// A line of <c>=======</c> alone is not a marker: it is also a Markdown heading underline.
    /// </remarks>
    IReadOnlyList<string> MarkersIn(string directory, IReadOnlyList<string> files);
}

public sealed class BaseMerge(IGitRunner git, ILogger<BaseMerge> logger) : IBaseMerge
{
    /// <summary>The same patience a fetch of a large repository gets as a push does.</summary>
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromMinutes(5);

    public async Task<IReadOnlyList<string>> TrialAsync(
        Run run,
        CancellationToken cancellationToken = default)
    {
        var directory = run.Directory!;

        await FetchAsync(run, cancellationToken);

        try
        {
            var started = await git.TryRunAsync(
                directory,
                ["merge", "--no-commit", "--no-ff", $"origin/{run.BaseBranch}"],
                cancellationToken: cancellationToken);

            if (!started.Succeeded && !await MergeInProgressAsync(directory, cancellationToken))
            {
                // Git refused before starting anything — uncommitted edits in files the base also
                // changed. Reporting "no conflict" then would let a conflicted branch land unchecked,
                // so this is a failure a retry tries again, the same as a failed fetch.
                throw new GitCommandException(
                    $"git merge exited with code {started.ExitCode}: {started.StandardError.Trim()}",
                    GitFailures.Classify(started.StandardError),
                    started.ExitCode,
                    started.StandardError);
            }

            return await ConflictedAsync(directory, cancellationToken);
        }
        finally
        {
            // A base already merged in, or a merge git refused, leaves nothing to abort, so this is
            // asked without throwing. It is not cancelled with the trial: a stop arriving anywhere
            // in it must still leave no merge open.
            await git.TryRunAsync(directory, ["merge", "--abort"], cancellationToken: CancellationToken.None);
        }
    }

    public async Task<IReadOnlyList<string>> StartAsync(
        Run run,
        CancellationToken cancellationToken = default)
    {
        var directory = run.Directory!;

        await CloseAnyMergeAsync(directory, cancellationToken);

        await FetchAsync(run, cancellationToken);

        var started = await git.TryRunAsync(
            directory,
            ["merge", "--no-commit", "--no-ff", $"origin/{run.BaseBranch}"],
            cancellationToken: cancellationToken);

        if (!started.Succeeded && !await MergeInProgressAsync(directory, cancellationToken))
        {
            throw new GitCommandException(
                $"git merge exited with code {started.ExitCode}: {started.StandardError.Trim()}",
                GitFailures.Classify(started.StandardError),
                started.ExitCode,
                started.StandardError);
        }

        return await ConflictedAsync(directory, cancellationToken);
    }

    public async Task AbortAsync(string directory, CancellationToken cancellationToken = default)
    {
        var aborted = await git.TryRunAsync(directory, ["merge", "--abort"], cancellationToken: cancellationToken);

        if (aborted.Succeeded)
        {
            return;
        }

        // git refuses to abort when the agent edited a file the merge had already staged, which the
        // Resolve prompt allows. Forgetting the merge alone would leave the base's changes staged and
        // the markers on disk for the next commit to take as ordinary work, so the tracked files go
        // back to HEAD as well. That also drops the agent's edits to tracked files, which a real
        // abort would keep; they are a failed step's leftovers, and a retried Resolve merges again.
        // Both run uncancelled, together: a stop between them would forget the merge and leave its
        // changes staged.
        if ((await git.TryRunAsync(
                directory,
                ["rev-parse", "-q", "--verify", "MERGE_HEAD"],
                cancellationToken: cancellationToken)).Succeeded)
        {
            await git.TryRunAsync(directory, ["merge", "--quit"], cancellationToken: CancellationToken.None);

            var reset = await git.TryRunAsync(
                directory,
                ["read-tree", "-u", "--reset", "HEAD"],
                cancellationToken: CancellationToken.None);

            if (!reset.Succeeded)
            {
                logger.LogWarning(
                    "Could not put {Directory} back after a refused merge abort: {Stderr}",
                    directory, reset.StandardError.Trim());
            }
        }
    }

    public Task CloseAnyAsync(string directory, CancellationToken cancellationToken = default) =>
        CloseAnyMergeAsync(directory, cancellationToken);

    public IReadOnlyList<string> MarkersIn(string directory, IReadOnlyList<string> files)
    {
        var marked = new List<string>();

        foreach (var file in files)
        {
            var path = Path.Combine(directory, file.Replace('/', Path.DirectorySeparatorChar));

            if (!File.Exists(path))
            {
                continue;
            }

            if (File.ReadLines(path).Any(line =>
                    line.StartsWith("<<<<<<< ", StringComparison.Ordinal)
                    || line.StartsWith(">>>>>>> ", StringComparison.Ordinal)))
            {
                marked.Add(file);
            }
        }

        return marked;
    }

    private async Task FetchAsync(Run run, CancellationToken cancellationToken)
    {
        await git.RunAsync(
            run.Directory!,
            ["fetch", "origin", run.BaseBranch!],
            FetchTimeout,
            cancellationToken);
    }

    private async Task CloseAnyMergeAsync(string directory, CancellationToken cancellationToken)
    {
        if (await MergeInProgressAsync(directory, cancellationToken))
        {
            await AbortAsync(directory, cancellationToken);
        }
    }

    /// <summary>Whether a merge is open, which is what <c>MERGE_HEAD</c> being there means.</summary>
    private async Task<bool> MergeInProgressAsync(string directory, CancellationToken cancellationToken) =>
        (await git.TryRunAsync(
            directory,
            ["rev-parse", "-q", "--verify", "MERGE_HEAD"],
            cancellationToken: cancellationToken)).Succeeded;

    private async Task<IReadOnlyList<string>> ConflictedAsync(
        string directory,
        CancellationToken cancellationToken)
    {
        var result = await git.TryRunAsync(
            directory,
            ["diff", "--name-only", "--diff-filter=U"],
            cancellationToken: cancellationToken);

        if (!result.Succeeded)
        {
            logger.LogWarning(
                "Could not list the conflicted files in {Directory}: {Stderr}",
                directory, result.StandardError.Trim());

            return [];
        }

        return result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(file => file.Trim())
            .Where(file => file.Length > 0)
            .ToList();
    }
}
