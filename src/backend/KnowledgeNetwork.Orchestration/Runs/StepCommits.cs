using KnowledgeNetwork.Orchestration.Git;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs;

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

    /// <summary>The body: what the agent said it did, in its own words.</summary>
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

    /// <summary>How much changed between two commits.</summary>
    Task<DiffSize> MeasureAsync(
        string directory,
        string from,
        string to,
        CancellationToken cancellationToken = default);

    /// <summary>The whole message of every commit between two points, oldest first.</summary>
    /// <remarks>
    /// What the agent actually said lives in the commit bodies, including the assumptions it was
    /// asked to write down at the end of every step. Reading them back out of git is how a run's
    /// own words reach a pull request without anything having to hold them in memory.
    /// </remarks>
    Task<IReadOnlyList<string>> MessagesAsync(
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

    /// <summary>A commit's body, with the git trailers a step writes still on the end.</summary>
    /// <remarks>
    /// A plan lives in the body of the Plan step's commit — that is the handoff decided in
    /// ADR-001 — so reading it back is how the Review step gets the plan without anything holding
    /// it in memory, including across a restart.
    /// </remarks>
    Task<string> BodyAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default);

    /// <summary>Writes the commit and returns what it is called.</summary>
    Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default);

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

public sealed class StepCommits(IGitRunner git, ILogger<StepCommits> logger) : IStepCommits
{
    /// <summary>
    /// Longer than an ordinary git command, because this one talks to GitHub. The same generous
    /// allowance the landing step's own push uses.
    /// </summary>
    private static readonly TimeSpan PushTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Everything except the tool's own bookkeeping folder, as git spells a pathspec.
    /// </summary>
    /// <remarks>
    /// One rule, and both questions below are asked through it: <b>nothing under
    /// <see cref="RunRecordFile.Folder"/> ever counts as a change the run made.</b> The run writes
    /// its own record into the working copy and commits it on purpose, so without this a run whose
    /// agent changed nothing would look as though it had changed one file — and would open a
    /// pointless pull request instead of reporting that it ended where it started.
    /// <para>
    /// Shared between the two rather than written out twice, because the two answers going out of
    /// step would be a bug nobody could see from either one alone.
    /// </para>
    /// </remarks>
    private static readonly string[] ExceptBookkeeping = [".", $":(exclude){RunRecordFile.Folder}"];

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

    public async Task<IReadOnlyList<string>> MessagesAsync(
        string directory,
        string from,
        string to,
        CancellationToken cancellationToken = default)
    {
        // Messages are separated by a zero byte rather than by blank lines, because a commit body
        // is full of blank lines and anything else would be guesswork about where one ends.
        var result = await git.RunAsync(
            directory,
            ["log", "--reverse", "--format=%B%x00", $"{from}..{to}"],
            cancellationToken: cancellationToken);

        return
        [
            .. result.StandardOutput
                .Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(message => message.Trim())
                .Where(message => message.Length > 0),
        ];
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

    public async Task<string> BodyAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default)
    {
        var result = await git.RunAsync(
            directory,
            ["log", "-1", "--format=%b", commit],
            cancellationToken: cancellationToken);

        return result.StandardOutput.Trim();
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
            await File.WriteAllTextAsync(
                messageFile,
                $"{request.Subject.Trim()}\n\n{request.Body.Trim()}\n",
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
                var staged = await git.TryRunAsync(
                    request.Directory,
                    ["add", "--", path],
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

    public async Task<bool> PushAsync(
        string directory,
        string branch,
        CancellationToken cancellationToken = default)
    {
        try
        {
            // --set-upstream so that anyone opening the working copy by hand afterwards finds a
            // branch that knows where it belongs, the same as the landing step's own push.
            await git.RunAsync(
                directory,
                ["push", "--set-upstream", "origin", branch],
                PushTimeout,
                cancellationToken);

            return true;
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Could not push {Branch} in {Directory}", branch, directory);

            return false;
        }
    }
}
