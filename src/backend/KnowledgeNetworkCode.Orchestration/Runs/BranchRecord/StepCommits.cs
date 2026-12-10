using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

/// <summary>How big a change is, in the two numbers anyone actually asks for.</summary>
/// <remarks>
/// Worth having for its own sake, not only for a commit message. "Three files in one corner"
/// against "forty files across everything" is the fastest honest signal there is about whether a
/// card was the right size, and it costs one git command.
/// </remarks>
public sealed record DiffSize(int Files, int Added, int Removed)
{
    public static readonly DiffSize Nothing = new(0, 0, 0);

    public bool IsNothing => Files == 0;

    /// <summary>The size as a person would say it.</summary>
    public string Describe() => Files switch
    {
        0 => "no files",
        1 => $"1 file, {Added} lines added and {Removed} removed",
        _ => $"{Files} files, {Added} lines added and {Removed} removed",
    };
}

/// <summary>What one finished step should record.</summary>
public sealed record StepCommitRequest
{
    /// <summary>The working copy to commit in.</summary>
    public required string Directory { get; init; }

    /// <summary>The first line, written to be read by a person scanning the branch.</summary>
    public required string Subject { get; init; }

    /// <summary>
    /// The body, when there is one. Empty for an ordinary step, whose words live in its own file
    /// (<c>ADR-007-step-words-live-in-files.md</c>); landing's cleanup commit is the one caller
    /// that still writes tool prose here.
    /// </summary>
    public string Body { get; init; } = "";

    /// <summary>The structured facts, written as git trailers.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Trailers { get; init; } = [];

    /// <summary>
    /// Whether to include the working copy's changes. False for a step that is only supposed to
    /// have thought, which then commits nothing but its own message.
    /// </summary>
    public bool StageEverything { get; init; }

    /// <summary>
    /// Individual paths to commit as well, whether or not <see cref="StageEverything"/> is set.
    /// </summary>
    /// <remarks>
    /// A list of paths rather than a flag named after whatever wants them, so that this stays
    /// ignorant of what its callers are carrying. The step that is only supposed to have thought
    /// still has to commit the run's own record, and that record cannot ride on a flag which exists
    /// precisely to keep such a step from committing files.
    /// </remarks>
    public IReadOnlyList<string> AlsoStage { get; init; } = [];
}

/// <summary>
/// Writes the commit that ends a step, and answers the small git questions the steps ask.
/// </summary>
/// <remarks>
/// <b>A step ends in a git commit, and that commit is the handoff</b> — the decision recorded in
/// <c>ADR-001-step-commits.md</c>. Every run already works in its own checked-out copy, so version
/// control is present before anyone asks for it, and using it as the record avoids inventing a
/// second one.
/// <para>
/// The agent never reaches any of this. It is denied git at launch, and every commit here is
/// written by deterministic code, which is what makes the resulting history trustworthy enough
/// for a later step to build on.
/// </para>
/// </remarks>
public interface IStepCommits
{
    /// <summary>The commit the working copy is currently on.</summary>
    Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether anything in the working copy differs from the last commit, including files nobody
    /// has told git about yet.
    /// </summary>
    /// <remarks>
    /// <b>Only the working copy knows what a run changed.</b> It cannot be read off the agent's
    /// output, because whether a model edits through the shell or through the file tools is the
    /// model's own habit. So every "did this actually change anything" question is asked here.
    /// </remarks>
    Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// The paths that differ from the last commit, including files nobody has told git about yet,
    /// leaving out only the runs' own records and words: both sides of a rename or a copy, each
    /// spelled as it is on disk.
    /// </summary>
    /// <remarks>
    /// A Review or a Check is told only to read, so the paths this names are the files it left
    /// behind — the ones committed apart from it rather than swept into the next step's commit
    /// (ADR-013 §5). The same bookkeeping rule applies as to <see cref="AnythingChangedAsync"/>:
    /// only the run's own records are left out, so a stray edit to the locked-files list, which
    /// sits in the same folder, is still named here and held as
    /// <see cref="ILockedFilesGuard.HeldAsync"/> holds it.
    /// </remarks>
    Task<IReadOnlyList<string>> ChangedPathsAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>
    /// The files the run has changed so far, one row for each path, measured from where it left its
    /// base branch.
    /// </summary>
    /// <remarks>
    /// <b>Committed work only.</b> A step that is still working has not recorded its edits yet, so
    /// they are not here. A rename is shown as the old path removed and the new path added, so each
    /// row carries one path and one kind.
    /// </remarks>
    Task<IReadOnlyList<ChangedFile>> ChangedFilesAsync(
        string directory,
        string baseBranch,
        string baseCommit,
        CancellationToken cancellationToken = default);

    /// <summary>How much changed between two commits.</summary>
    Task<DiffSize> MeasureAsync(
        string directory,
        string from,
        string to,
        CancellationToken cancellationToken = default);

    /// <summary>Everything that changed between a commit and the working copy's head, as diff text.</summary>
    /// <remarks>
    /// The change a Review step judges, read from git rather than remembered, so a run restarted
    /// between the change and the review still has it. The same bookkeeping rule applies as to the
    /// other questions: the run's own record is not work the run did, so it is not handed to a
    /// reviewer as though the agent had written it. An empty string means nothing changed.
    /// </remarks>
    Task<string> DiffAsync(
        string directory,
        string from,
        CancellationToken cancellationToken = default);

    /// <summary>What one step's commit changed, as diff text, or empty when it changed nothing.</summary>
    /// <remarks>
    /// A merge commit is read as git's combined diff, so a Resolve shows only the hunks where the
    /// resolution differs from both parents and not everything the base branch brought in. A
    /// resolution that keeps one side whole differs from no parent and is therefore empty here;
    /// <see cref="MergeSideChangesAsync"/> is the read that shows what it did to each side. The same
    /// bookkeeping rule applies as to <see cref="DiffAsync"/>.
    /// </remarks>
    Task<string> CommitChangeAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What a merge commit's resolution changed compared with each of its parents, limited to these
    /// paths, in parent order: the branch merged into first, the branch merged in second.
    /// </summary>
    /// <remarks>
    /// A combined diff shows only the hunks that differ from every parent, so a resolution that keeps
    /// one side whole leaves it empty and tells a reviewer nothing. This read is that missing fact:
    /// the side it kept is empty, and the side it dropped shows the change that went with it. Empty
    /// when there are no paths or no parents. A commit git cannot read is not empty: it throws, as
    /// the other reads do.
    /// </remarks>
    Task<IReadOnlyList<string>> MergeSideChangesAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What each side of a merge has done since the two last agreed, for these paths: the two commit
    /// counts, how many of each side's commits touched the paths, and the newest of those, newest first.
    /// </summary>
    /// <remarks>
    /// The sides are <paramref name="first"/> and <paramref name="second"/> in parent order, the
    /// branch merged into first. Nothing here knows which side is a run's. The range is git's
    /// symmetric <c>first...second</c>, so no merge base is looked up. Empty when there are no paths.
    /// A failure, including two sides with no common ancestor, throws as the other reads do.
    /// </remarks>
    Task<MergeHistory> MergeHistoryAsync(
        string directory,
        string first,
        string second,
        IReadOnlyList<string> paths,
        int newest,
        CancellationToken cancellationToken = default);

    /// <summary>A file's text out of a commit, as <c>git show &lt;commit&gt;:&lt;path&gt;</c> prints it.</summary>
    /// <remarks>
    /// A step's words live in its own file, sealed by its commit (<c>ADR-007</c>), so reading an
    /// earlier step's words is reading its file out of that commit — never off disk, where the
    /// agent it is judging may have mangled it, and never from memory, so a run restarted between
    /// two steps reads the same words. Empty when the commit or the path is not there: an old run
    /// has no files, and absence means empty rather than an error.
    /// </remarks>
    Task<string> FileAsync(
        string directory,
        string commit,
        string path,
        CancellationToken cancellationToken = default);

    /// <summary>Writes the commit and returns what it is called.</summary>
    Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts the working copy's tracked files back to a commit, and removes what was not tracked.
    /// </summary>
    /// <remarks>
    /// A retry goes back to the retried step's starting point (<c>ADR-003</c> rule 3,
    /// <c>STEP_MOVES_SPEC.md</c> §3): the tracked files are read out of the commit, and anything
    /// the ended attempt left untracked is cleaned away. <b>HEAD does not move</b>: the commit is
    /// put into the index and the working tree only, so the branch keeps every attempt and the next
    /// commit's parent is whatever the ended attempt left.
    /// <para>
    /// <c>-fd</c> and not <c>-x</c>, so an ignored folder such as <c>node_modules</c> stays and a
    /// retry does not pay for a fresh install it never asked for.
    /// </para>
    /// </remarks>
    Task RestoreAsync(string directory, string commit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts the named files back to a commit's version and touches nothing else.
    /// </summary>
    /// <remarks>
    /// <b>Never throws</b> for a file git refuses: one the commit does not hold stays as it is, and
    /// the others still go back. The caller is putting back files it moved or rebuilt, and a file it
    /// cannot put back is no reason to fail the step or the retry around it.
    /// </remarks>
    Task RestoreFilesAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Pushes a working copy's branch to <c>origin</c>, letting a failure through.
    /// </summary>
    /// <remarks>
    /// <b>Throws.</b> Landing must know a push did not happen, because nothing was published when
    /// it did not. <see cref="PushAsync"/> is the one that never does.
    /// </remarks>
    /// <exception cref="GitCommandException">git could not push the branch, or ran past the network time limit.</exception>
    Task PushOrThrowAsync(string directory, string branch, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pushes a working copy's branch to <c>origin</c>, so the branch on GitHub is never far
    /// behind what is on disk.
    /// </summary>
    /// <remarks>
    /// <b>Never throws.</b> A step that otherwise succeeded must not be turned into a failure by a
    /// push that could not reach the network, so every way this can go wrong is caught here and
    /// turned into a plain <c>false</c>. The next push carries what this one could not, because
    /// that is how <c>git push</c> works.
    /// </remarks>
    /// <returns>Whether the push succeeded.</returns>
    Task<bool> PushAsync(string directory, string branch, CancellationToken cancellationToken = default);
}

public sealed class StepCommits(
    IGitRunner git,
    IOptions<WorkspaceOptions> options,
    ILogger<StepCommits> logger) : IStepCommits
{
    /// <summary>
    /// Everything except the runs' own records, as git spells a pathspec.
    /// </summary>
    /// <remarks>
    /// One rule, and the change checks below are asked through it: <b>nothing under
    /// <see cref="RunRecordFile.RunsFolder"/> ever counts as a change the run made.</b> The run
    /// writes its own record and step files into the working copy and commits them on purpose, so
    /// without this a run whose agent changed nothing would look as though it had changed one file
    /// — and would open a pointless pull request instead of reporting that it ended where it
    /// started.
    /// <para>
    /// The rest of <see cref="RunRecordFile.Folder"/> is not bookkeeping. A run's card may change
    /// the locked-files list, the settings or a profile there, and a profile is reviewed like code
    /// (ADR-012 §5), so those changes count, are measured and are handed to a reviewer.
    /// </para>
    /// <para>
    /// Shared between them rather than written out twice, because the answers going out of step
    /// would be a bug nobody could see from any one of them alone.
    /// </para>
    /// </remarks>
    private static readonly string[] ExceptBookkeeping = [".", $":(exclude){RunRecordFile.RunsFolder}"];

    public async Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default)
    {
        var result = await git.RunAsync(directory, ["rev-parse", "HEAD"], cancellationToken: cancellationToken);

        return result.StandardOutput.Trim();
    }

    public async Task<bool> AnythingChangedAsync(
        string directory,
        CancellationToken cancellationToken = default)
    {
        var result = await git.RunAsync(
            directory,
            ["status", "--porcelain", "--", .. ExceptBookkeeping],
            cancellationToken: cancellationToken);

        return result.StandardOutput.Trim().Length > 0;
    }

    public async Task<IReadOnlyList<string>> ChangedPathsAsync(
        string directory,
        CancellationToken cancellationToken = default)
    {
        // -z, because without it git quotes and escapes any unusual name ("caf\303\251.md"), and
        // that spelling names no file when it is handed back to git add.
        var result = await git.RunAsync(
            directory,
            [
                "status", "--porcelain=v1", "-z", "--untracked-files=all", "--",
                ".", $":(exclude){RunRecordFile.RunsFolder}",
            ],
            cancellationToken: cancellationToken);

        var paths = new List<string>();
        var entries = result.StandardOutput.Split('\0');

        for (var at = 0; at < entries.Length; at++)
        {
            // An entry is two status letters, a space, then the path. Anything shorter is not a
            // file git named.
            if (entries[at].Length < 4)
            {
                continue;
            }

            paths.Add(entries[at][3..]);

            // A rename or a copy is followed by the path it came from, as an entry of its own.
            // Both are named, so committing them records the old path's deletion too.
            if (entries[at][0] is 'R' or 'C' && at + 1 < entries.Length)
            {
                paths.Add(entries[++at]);
            }
        }

        return paths;
    }

    public async Task<IReadOnlyList<ChangedFile>> ChangedFilesAsync(
        string directory,
        string baseBranch,
        string baseCommit,
        CancellationToken cancellationToken = default)
    {
        // The merge base is where the branch and its base last shared, so a base merged into the
        // branch by a Resolve is not counted as the run's own change. The stored commit is the
        // answer when git cannot find that ancestor: an older run, or a base never fetched.
        var mergeBase = await git.TryRunAsync(
            directory,
            ["--no-optional-locks", "merge-base", "HEAD", $"origin/{baseBranch}"],
            cancellationToken: cancellationToken);

        var start = mergeBase.Succeeded && mergeBase.StandardOutput.Trim() is { Length: > 0 } found
            ? found
            : baseCommit;

        // --no-optional-locks: an AI may ask at any moment while the tool is committing a step in
        // the same folder, and this read must never hold a lock that commit needs.
        var result = await git.RunAsync(
            directory,
            [
                "--no-optional-locks", "diff", "--name-status", "-z", "--no-renames",
                start, "HEAD", "--", .. ExceptBookkeeping,
            ],
            cancellationToken: cancellationToken);

        var entries = result.StandardOutput.Split('\0');
        var files = new List<ChangedFile>();

        for (var at = 0; at + 1 < entries.Length; at += 2)
        {
            files.Add(new ChangedFile(entries[at + 1], entries[at] switch
            {
                "A" => FileChange.Added,
                "D" => FileChange.Removed,
                _ => FileChange.Changed,
            }));
        }

        return files.OrderBy(file => file.Path, StringComparer.Ordinal).ToList();
    }

    public async Task<DiffSize> MeasureAsync(
        string directory,
        string from,
        string to,
        CancellationToken cancellationToken = default)
    {
        var result = await git.RunAsync(
            directory,
            ["diff", "--numstat", from, to, "--", .. ExceptBookkeeping],
            cancellationToken: cancellationToken);

        var files = 0;
        var added = 0;
        var removed = 0;

        foreach (var line in result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var columns = line.Split('\t');

            if (columns.Length < 3)
            {
                continue;
            }

            files++;

            // A binary file reports "-" for both counts rather than a number. It still changed,
            // so it counts as a file and contributes no lines.
            if (int.TryParse(columns[0], out var a)) added += a;
            if (int.TryParse(columns[1], out var r)) removed += r;
        }

        return new DiffSize(files, added, removed);
    }

    public async Task<string> DiffAsync(
        string directory,
        string from,
        CancellationToken cancellationToken = default)
    {
        var result = await git.RunAsync(
            directory,
            ["diff", from, "HEAD", "--", .. ExceptBookkeeping],
            cancellationToken: cancellationToken);

        return result.StandardOutput.Trim();
    }

    public async Task<string> CommitChangeAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default)
    {
        // --cc shows a merge's combined diff and an ordinary commit's own diff, so one read serves
        // both a Fix and a Resolve.
        var result = await git.RunAsync(
            directory,
            ["show", "--format=", "--cc", commit, "--", .. ExceptBookkeeping],
            cancellationToken: cancellationToken);

        return result.StandardOutput.Trim();
    }

    public async Task<IReadOnlyList<string>> MergeSideChangesAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        if (paths.Count == 0)
        {
            return [];
        }

        // Parent order is git's: the branch the merge was made on, then the branch merged in. The
        // caller names them; nothing here knows which one is a run's.
        var parents = (await git.RunAsync(
                directory,
                ["show", "-s", "--format=%P", commit],
                cancellationToken: cancellationToken))
            .StandardOutput
            .Trim()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var sides = new List<string>(parents.Length);

        foreach (var parent in parents)
        {
            var result = await git.RunAsync(
                directory,
                ["--literal-pathspecs", "diff", parent, commit, "--", .. paths],
                cancellationToken: cancellationToken);

            sides.Add(result.StandardOutput.Trim());
        }

        return sides;
    }

    public async Task<MergeHistory> MergeHistoryAsync(
        string directory,
        string first,
        string second,
        IReadOnlyList<string> paths,
        int newest,
        CancellationToken cancellationToken = default)
    {
        if (paths.Count == 0)
        {
            return MergeHistory.Nothing;
        }

        var range = $"{first}...{second}";

        var counts = (await git.RunAsync(
                directory,
                ["--literal-pathspecs", "rev-list", "--left-right", "--count", range],
                cancellationToken: cancellationToken))
            .StandardOutput
            .Split(['\t', ' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);

        var firstCount = counts.Length > 0 && int.TryParse(counts[0], out var left) ? left : 0;
        var secondCount = counts.Length > 1 && int.TryParse(counts[1], out var right) ? right : 0;

        // -c core.quotepath=false so a name comes back as it is on disk rather than escaped as
        // "caf\303\251.md", and --literal-pathspecs so "a[1].md" is a name and not a pattern.
        var log = await git.RunAsync(
            directory,
            [
                "--literal-pathspecs", "-c", "core.quotepath=false",
                "log", "--left-right", "--name-only", "--format=%m%h%x09%s", range, "--", .. paths,
            ],
            cancellationToken: cancellationToken);

        var firstHistory = new List<(string Id, string Subject, List<string> Paths)>();
        var secondHistory = new List<(string Id, string Subject, List<string> Paths)>();
        List<string>? open = null;

        foreach (var raw in log.StandardOutput.Split('\n'))
        {
            var line = raw.TrimEnd('\r');

            if (line.Length == 0)
            {
                continue;
            }

            var side = line[0] is '<' or '>' ? line[0] : '\0';
            var tab = line.IndexOf('\t');

            if (side != '\0' && tab > 1)
            {
                var commit = (line[1..tab], line[(tab + 1)..], new List<string>());

                (side == '<' ? firstHistory : secondHistory).Add(commit);
                open = commit.Item3;

                continue;
            }

            // A commit git listed with no file names of its own leaves nothing to attach these to.
            open?.Add(line);
        }

        return new MergeHistory(
            Side(firstCount, firstHistory, newest),
            Side(secondCount, secondHistory, newest));
    }

    private static MergeSideHistory Side(
        int commits,
        IReadOnlyList<(string Id, string Subject, List<string> Paths)> history,
        int newest) =>
        new(
            commits,
            history.Count,
            history
                .Take(Math.Max(newest, 0))
                .Select(commit => new HistoryCommit(commit.Id, commit.Subject, commit.Paths))
                .ToList());

    public async Task<string> FileAsync(
        string directory,
        string commit,
        string path,
        CancellationToken cancellationToken = default)
    {
        // Asked without throwing: a commit that is not there and a path that is not in it are both
        // ordinary answers — an old run has no files — rather than failures of the step reading.
        var result = await git.TryRunAsync(
            directory,
            ["show", $"{commit}:{path}"],
            cancellationToken: cancellationToken);

        return result.Succeeded ? result.StandardOutput.Trim() : "";
    }

    public async Task<string> WriteAsync(
        StepCommitRequest request,
        CancellationToken cancellationToken = default)
    {
        // Deliberately outside the working copy. A scratch file inside it would show up as an
        // uncommitted change and be swept into the very commit it is describing.
        var messageFile = Path.Combine(Path.GetTempPath(), $"kn-step-{Guid.NewGuid():N}.txt");

        try
        {
            // No body means no blank paragraph between the subject and the trailers: a step's words
            // live in its file, and this message is the one-line shape of the run (ADR-007 §4).
            var body = request.Body.Trim();

            await File.WriteAllTextAsync(
                messageFile,
                body.Length > 0 ? $"{request.Subject.Trim()}\n\n{body}\n" : $"{request.Subject.Trim()}\n",
                cancellationToken);

            if (request.Trailers.Count > 0)
            {
                // Built by git rather than by joining strings, because git only recognises a
                // trailer block if it is the last paragraph and every line in it parses. A stray
                // blank line breaks the block silently, and then nothing downstream can read it.
                await git.RunAsync(
                    request.Directory,
                    [
                        "interpret-trailers", "--in-place",
                        .. request.Trailers.SelectMany(t => (string[])["--trailer", $"{t.Key}: {t.Value}"]),
                        messageFile,
                    ],
                    cancellationToken: cancellationToken);
            }

            if (request.StageEverything)
            {
                await git.RunAsync(request.Directory, ["add", "--all"], cancellationToken: cancellationToken);
            }

            foreach (var path in request.AlsoStage)
            {
                // Asked without throwing, and a refusal is logged rather than raised. A path here
                // is something committed alongside the step rather than the step's own work, and
                // one that could not be staged — because whatever was going to write it did not —
                // must not take the record of the step down with it. Staging a path that has been
                // deleted records the deletion, which is how the record is cleared away at the end.
                // Literal, because a path here is a name on disk, not a pattern: without it
                // "a[1].md" also stages "a1.md", and a leading ":" is read as pathspec magic. A
                // folder still stages everything under it.
                var staged = await git.TryRunAsync(
                    request.Directory,
                    ["--literal-pathspecs", "add", "--", path],
                    cancellationToken: cancellationToken);

                if (!staged.Succeeded)
                {
                    logger.LogWarning(
                        "Could not stage {Path} in {Directory}: {Stderr}",
                        path, request.Directory, staged.StandardError.Trim());
                }
            }

            await git.RunAsync(
                request.Directory,
                [
                    "commit",

                    // A step that changed nothing still commits: a failure that leaves nothing
                    // behind cannot be examined, retried from, or shown to anyone.
                    "--allow-empty",

                    // Whitespace only. The default cleanup deletes every line starting with "#",
                    // and an agent's summary written in markdown is full of them.
                    "--cleanup=whitespace",

                    "--file", messageFile,
                ],
                cancellationToken: cancellationToken);

            var sha = await HeadAsync(request.Directory, cancellationToken);

            logger.LogDebug("Wrote step commit {Sha} in {Directory}", sha[..7], request.Directory);

            return sha;
        }
        finally
        {
            try
            {
                File.Delete(messageFile);
            }
            catch (IOException)
            {
                // A scratch file left in the temporary folder is not worth failing a step over.
            }
        }
    }

    public async Task RestoreAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default)
    {
        await git.RunAsync(
            directory,
            ["read-tree", "-u", "--reset", commit],
            cancellationToken: cancellationToken);

        await git.RunAsync(directory, ["clean", "-fd"], cancellationToken: cancellationToken);

        // A merge left open by the ended attempt survives read-tree, and the next commit of any
        // step would then become a merge. Forgotten here so a retried Resolve merges from scratch;
        // the index and the working tree are already at the starting point.
        await git.TryRunAsync(directory, ["merge", "--quit"], cancellationToken: cancellationToken);
    }

    public async Task RestoreFilesAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        foreach (var path in paths)
        {
            // One path to a command, because a path the commit does not hold fails the whole of it.
            // Literal, for the reason the staging above is.
            var restored = await git.TryRunAsync(
                directory,
                ["--literal-pathspecs", "checkout", commit, "--", path],
                cancellationToken: cancellationToken);

            if (!restored.Succeeded)
            {
                logger.LogDebug(
                    "Could not restore {Path} from {Commit} in {Directory}: {Stderr}",
                    path, commit, directory, restored.StandardError.Trim());
            }
        }
    }

    public async Task PushOrThrowAsync(
        string directory,
        string branch,
        CancellationToken cancellationToken = default)
    {
        // --set-upstream so that anyone opening the working copy by hand afterwards finds a
        // branch that knows where it belongs.
        await git.RunAsync(
            directory,
            ["push", "--set-upstream", "origin", branch],
            options.Value.NetworkTimeout,
            cancellationToken);
    }

    public async Task<bool> PushAsync(
        string directory,
        string branch,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await PushOrThrowAsync(directory, branch, cancellationToken);

            return true;
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Could not push {Branch} in {Directory}", branch, directory);

            return false;
        }
    }
}
