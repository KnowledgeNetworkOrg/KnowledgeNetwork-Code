using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Files;

/// <summary>
/// A bare origin with a working copy arranged the way a run's is, built once per test process in
/// named shapes, so a test spends git only on the verbs its assertion names.
/// </summary>
/// <remarks>
/// Every shape starts from <see cref="Shape.BaseOnTheRunBranch"/>: a bare origin with one commit
/// and a working copy on the run branch at it. A shape that needs the origin to have moved adds
/// those commits itself, so a test that fetches brings real objects. No shape leaves a merge open;
/// <see cref="Shape.TheRunMergedTheBase"/> arrives with its merge already committed.
/// <para>
/// The working copy is a plain clone rather than a worktree: a worktree's <c>.git</c> is a file
/// naming an absolute path in a shared clone, which a recursive copy breaks, and neither
/// <c>BaseMerge</c> nor <c>ResolveStep</c> reads worktree state. The clone's remote is a
/// placeholder in the template, rewritten to the copy's own origin as it is copied, so a push from
/// one test reaches no other test and not the template.
/// </para>
/// <para>
/// The build runs git with no counting wrapper, so its programs are reported as unattributed
/// rather than charged to whichever test asked for the shape first; that keeps a launch check from
/// failing on an accident of test order. Each shape is built once per process, and each test gets a
/// recursive copy of it in a folder of its own, which starts no git program at all.
/// </para>
/// <para>
/// A shape is copied from the shape it extends, so a start several shapes share is built only
/// once. A shape that reads a finished merge fetches and merges inside its build.
/// </para>
/// </remarks>
internal sealed class PreparedOriginRepository : ITestRepository, IDisposable
{
    private const string BranchName = "run/31-the-agent-steps-0badcafe";

    private const string OriginPlaceholder = "__origin__";

    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static readonly Dictionary<Shape, Prepared> Templates = [];

    private static Prepared? _base;

    private static int _builds;

    private readonly TempFolder _folder;

    private PreparedOriginRepository(
        TempFolder folder, string directory, string origin, IGitRunner git, string baseCommit, string? allowCommit)
    {
        _folder = folder;
        Directory = directory;
        Origin = origin;
        Git = git;
        BaseCommit = baseCommit;
        AllowCommit = allowCommit;
    }

    /// <summary>
    /// The starts the landing, step, resolve, base-merge and locked-files tests need: a first commit
    /// on the run branch, and what a test's own verbs would otherwise have to arrange.
    /// </summary>
    internal enum Shape
    {
        /// <summary>The first commit, with a working copy on the run branch and nothing else.</summary>
        BaseOnTheRunBranch,

        /// <summary>Both sides changed <c>README.md</c>, so the merge conflicts.</summary>
        BaseChangedTheSameLine,

        /// <summary>Each side changed a file of its own, so the merge is clean.</summary>
        BaseChangedDifferentFiles,

        /// <summary>
        /// Both sides changed <c>README.md</c>, and the base added <c>their-file.txt</c> in a second
        /// commit, so the merge conflicts and brings a file in with it.
        /// </summary>
        BaseChangedTheSameLineAndAddedAFile,

        /// <summary>
        /// The list and <c>CLAUDE.md</c> "one, two, three" on the base, fast-forwarded onto the
        /// run's branch.
        /// </summary>
        ListAndClaudeMarkedOneTwoThree,

        /// <summary>That start, then an Allow of the file, then a base that changed another line.</summary>
        AllowedThenTheBaseChangedAnotherLine,

        /// <summary>
        /// That start, then an Allow, then a base that changed the same line: the merge conflicts and
        /// is resolved with the base's text.
        /// </summary>
        AllowedThenTheBaseChangedTheSameLine,

        /// <summary>
        /// That start, then the run changed the file and a newer base was merged and resolved by hand.
        /// </summary>
        ResolvedTheRunsChangeIntoTheBase,

        /// <summary>
        /// That start, then an executable Allow, a newer base, and a later step's change of the file.
        /// </summary>
        AllowedWithTheModeAndALaterStep,

        /// <summary>That start, then an Allow, then a base that made the file executable too.</summary>
        AllowedThenTheBaseMadeItExecutable,

        /// <summary>
        /// The list and <c>CLAUDE.md</c> "rules" fast-forwarded, then a base commit that added a
        /// locked file, merged.
        /// </summary>
        TheBaseBroughtALockedFileInCleanly,

        /// <summary>The run's plan committed empty, then its change to <c>Landing.cs</c>.</summary>
        TheRunChangedAFile,

        /// <summary>That, then the run's record and its plan words committed as plain files.</summary>
        TheRunKeptItsRecordAndPlanWords,

        /// <summary>The run's change, then the base moved and merged into the run's branch.</summary>
        TheRunMergedTheBase,

        /// <summary>The list and <c>CLAUDE.md</c> "one, two, three", then the run changed <c>CLAUDE.md</c>.</summary>
        TheRunChangedTheLockedFile,
    }

    /// <summary>The working copy a run would have been given.</summary>
    public string Directory { get; }

    /// <summary>The bare repository the copy pushes to.</summary>
    public string Origin { get; }

    public string Path => Directory;

    public IGitRunner Git { get; }

    public IStepCommits Commits =>
        new StepCommits(Git, Options.Create(new WorkspaceOptions()), NullLogger<StepCommits>.Instance);

    /// <summary>The branch the working copy is on.</summary>
    public string Branch => BranchName;

    /// <summary>The commit the run's branch was cut from.</summary>
    public string BaseCommit { get; }

    /// <summary>The commit an Allow named, where a later commit sits on top of it.</summary>
    public string? AllowCommit { get; }

    public static async Task<PreparedOriginRepository> NewAsync(Shape shape)
    {
        var prepared = await PreparedAsync(shape);
        var folder = new TempFolder("kn-copy-");

        TemplateRepository.Copy(prepared.Path, folder.Path);
        PointAtItsOwnOrigin(folder.Path);

        return new PreparedOriginRepository(
            folder,
            System.IO.Path.Combine(folder.Path, "work"),
            System.IO.Path.Combine(folder.Path, "origin.git"),
            RealGitRunnerBuilder.Build(),
            prepared.BaseCommit,
            prepared.AllowCommit);
    }

    public async Task WriteAsync(string relativePath, string contents)
    {
        await WriteFileAsync(Directory, relativePath, contents);
    }

    /// <summary>Whether the branch has arrived at the far end.</summary>
    public async Task<bool> OriginHasBranchAsync(string branch)
    {
        var found = await Git.TryRunAsync(Origin, ["rev-parse", "--verify", $"refs/heads/{branch}"]);

        return found.Succeeded;
    }

    /// <summary>The paths one commit touched, which is how "and nothing else" is checked.</summary>
    public async Task<string> FilesInHeadAsync()
    {
        var result = await Git.RunAsync(Directory, ["show", "--name-only", "--format=", "HEAD"]);

        return result.StandardOutput.Trim();
    }

    public void Dispose() => _folder.Dispose();

    private static async Task<Prepared> PreparedAsync(Shape shape)
    {
        await Gate.WaitAsync();

        try
        {
            return await PreparedUnderLockAsync(shape);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<Prepared> PreparedUnderLockAsync(Shape shape)
    {
        if (Templates.TryGetValue(shape, out var ready))
        {
            return ready;
        }

        if (shape == Shape.BaseOnTheRunBranch)
        {
            return _base ??= await BuildBaseAsync();
        }

        var parent = await PreparedUnderLockAsync(ParentOf(shape)!.Value);

        var prepared = await BuildAsync(shape, parent);

        Templates[shape] = prepared;

        return prepared;
    }

    /// <summary>The shape each one is copied from, before its own tail is arranged; null for the base.</summary>
    private static Shape? ParentOf(Shape shape) => shape switch
    {
        Shape.BaseOnTheRunBranch => null,
        Shape.TheRunKeptItsRecordAndPlanWords
            or Shape.TheRunMergedTheBase => Shape.TheRunChangedAFile,
        Shape.TheRunChangedTheLockedFile
            or Shape.AllowedThenTheBaseChangedAnotherLine
            or Shape.AllowedThenTheBaseChangedTheSameLine
            or Shape.ResolvedTheRunsChangeIntoTheBase
            or Shape.AllowedWithTheModeAndALaterStep
            or Shape.AllowedThenTheBaseMadeItExecutable => Shape.ListAndClaudeMarkedOneTwoThree,
        _ => Shape.BaseOnTheRunBranch,
    };

    private static async Task<Prepared> BuildBaseAsync()
    {
        var folder = new TempFolder("kn-template-");

        TemplateRepository.KeepUntilProcessEnds(folder);

        var git = RealGitRunnerBuilder.BuildUncounted();
        var origin = System.IO.Path.Combine(folder.Path, "origin.git");

        System.IO.Directory.CreateDirectory(origin);

        await git.RunAsync(origin, ["init", "--bare", "--initial-branch=main"]);

        // A first commit has to arrive from a clone before anything can be cut from the origin.
        using var seed = new TempFolder("kn-template-");

        await git.RunAsync(folder.Path, ["clone", origin, seed.Path]);
        await ConfigureAsync(git, seed.Path);
        await WriteFileAsync(seed.Path, "README.md", "start\n");
        await git.RunAsync(seed.Path, ["add", "--all"]);
        await git.RunAsync(seed.Path, ["commit", "--message", "First commit"]);
        await git.RunAsync(seed.Path, ["push", "origin", "main"]);

        var head = await HeadAsync(git, seed.Path);
        var directory = System.IO.Path.Combine(folder.Path, "work");

        await git.RunAsync(folder.Path, ["clone", origin, directory]);
        await ConfigureAsync(git, directory);
        await git.RunAsync(directory, ["checkout", "-b", BranchName]);

        // A copy rewrites this to its own origin, so the template names no reachable one.
        await git.RunAsync(directory, ["remote", "set-url", "origin", OriginPlaceholder]);

        var prepared = new Prepared(folder.Path, head, null);

        Report(Shape.BaseOnTheRunBranch.ToString(), head);

        return prepared;
    }

    private static async Task<Prepared> BuildAsync(Shape shape, Prepared parent)
    {
        var folder = new TempFolder("kn-template-");

        TemplateRepository.KeepUntilProcessEnds(folder);
        TemplateRepository.Copy(parent.Path, folder.Path);

        var git = RealGitRunnerBuilder.BuildUncounted();
        var origin = System.IO.Path.Combine(folder.Path, "origin.git");
        var directory = System.IO.Path.Combine(folder.Path, "work");

        // A copy of the shape it extends already holds a working copy, so the tail continues in it
        // and only the remote has to name this copy's origin.
        await git.RunAsync(directory, ["remote", "set-url", "origin", origin]);

        string? allowCommit = null;

        switch (shape)
        {
            case Shape.TheRunChangedAFile:
                await git.RunAsync(
                    directory,
                    ["commit", "--allow-empty", "--message", "Plan #35 — Land a finished run as a pull request"]);
                await WriteFileAsync(directory, "Landing.cs", "// the change\n");
                await CommitAllAsync(git, directory, "Change #35 — Land a finished run as a pull request");
                break;

            case Shape.TheRunKeptItsRecordAndPlanWords:
                await WriteFileAsync(directory, ".kncode/runs/0badcafe.md", "# The run\n");
                await WriteFileAsync(directory, ".kncode/runs/0badcafe/002-plan-claude.md", "1. The plan.\n");
                await CommitAllAsync(git, directory, "Plan #35 — Land a finished run as a pull request");
                break;

            case Shape.TheRunMergedTheBase:
                await MoveBaseAsync(git, origin, ("theirs.txt", "one\ntwo\nthree\nfour\nfive\n"));
                await git.RunAsync(directory, ["fetch", "origin"]);
                await git.RunAsync(
                    directory, ["merge", "--no-ff", "origin/main", "--message", "Merge the base"]);
                break;

            case Shape.TheRunChangedTheLockedFile:
                await WriteFileAsync(directory, "CLAUDE.md", "rules, changed\n");
                await CommitAllAsync(git, directory, "Change #35");
                break;

            case Shape.BaseChangedTheSameLine:
                await WriteFileAsync(directory, "README.md", "ours\n");
                await CommitAllAsync(git, directory, "Change #31");
                await MoveBaseAsync(git, origin, ("README.md", "theirs\n"));
                break;

            case Shape.BaseChangedDifferentFiles:
                await WriteFileAsync(directory, "our-file.txt", "ours\n");
                await CommitAllAsync(git, directory, "Change #31");
                await MoveBaseAsync(git, origin, ("their-file.txt", "theirs\n"));
                break;

            case Shape.BaseChangedTheSameLineAndAddedAFile:
                await WriteFileAsync(directory, "README.md", "ours\n");
                await CommitAllAsync(git, directory, "Change #31");
                await MoveBaseAsync(git, origin, ("README.md", "theirs\n"), ("their-file.txt", "theirs\n"));
                break;

            case Shape.ListAndClaudeMarkedOneTwoThree:
                await MoveBaseAsync(git, origin, (LockedFiles.ListPath, LockedFilesList.Text));
                await MoveBaseAsync(git, origin, ("CLAUDE.md", "one\ntwo\nthree\n"));
                await FetchAndMergeFastForwardAsync(git, directory);
                break;

            case Shape.AllowedThenTheBaseChangedAnotherLine:
                await WriteFileAsync(directory, "CLAUDE.md", "one allowed\ntwo\nthree\n");
                await CommitAllAsync(git, directory, "Approve");
                allowCommit = await HeadAsync(git, directory);

                await MoveBaseAsync(git, origin, ("CLAUDE.md", "one\ntwo\nthree from the base\n"));
                await FetchAndMergeAsync(git, directory);
                break;

            case Shape.AllowedThenTheBaseChangedTheSameLine:
                await WriteFileAsync(directory, "CLAUDE.md", "one allowed\ntwo\nthree\n");
                await CommitAllAsync(git, directory, "Approve");
                allowCommit = await HeadAsync(git, directory);

                await MoveBaseAsync(git, origin, ("CLAUDE.md", "one from the base\ntwo\nthree\n"));
                await git.RunAsync(directory, ["fetch", "origin"]);
                await git.TryRunAsync(directory, ["merge", "--no-edit", "origin/main"]);
                await WriteFileAsync(directory, "CLAUDE.md", "one from the base\ntwo\nthree\n");
                await git.RunAsync(directory, ["add", "CLAUDE.md"]);
                await git.RunAsync(directory, ["commit", "--no-edit"]);
                break;

            case Shape.ResolvedTheRunsChangeIntoTheBase:
                await WriteFileAsync(directory, "CLAUDE.md", "the run's\n");
                await CommitAllAsync(git, directory, "The run's step");

                await MoveBaseAsync(git, origin, ("CLAUDE.md", "one from the base\ntwo\nthree\n"));
                await git.RunAsync(directory, ["fetch", "origin"]);
                await git.TryRunAsync(directory, ["merge", "--no-edit", "origin/main"]);
                await WriteFileAsync(directory, "CLAUDE.md", "one from the base\ntwo from the run\nthree\n");
                await git.RunAsync(directory, ["add", "CLAUDE.md"]);
                await git.RunAsync(directory, ["commit", "--no-edit"]);
                break;

            case Shape.AllowedWithTheModeAndALaterStep:
                await WriteFileAsync(directory, "CLAUDE.md", "one allowed\ntwo\nthree\n");
                await git.RunAsync(directory, ["add", "CLAUDE.md"]);
                await git.RunAsync(directory, ["update-index", "--chmod=+x", "CLAUDE.md"]);
                await git.RunAsync(directory, ["commit", "--message", "Approve"]);
                allowCommit = await HeadAsync(git, directory);

                await MoveBaseAsync(git, origin, ("CLAUDE.md", "one\ntwo\nthree from the base\n"));
                await FetchAndMergeAsync(git, directory);
                await WriteFileAsync(directory, "CLAUDE.md", "something else\n");
                await CommitAllAsync(git, directory, "A later step's change");
                break;

            case Shape.AllowedThenTheBaseMadeItExecutable:
                await WriteFileAsync(directory, "CLAUDE.md", "one allowed\ntwo\nthree\n");
                await CommitAllAsync(git, directory, "Approve");
                allowCommit = await HeadAsync(git, directory);

                await MoveBaseToExecutableAsync(git, origin, "CLAUDE.md", "one\ntwo\nthree from the base\n");
                await FetchAndMergeAsync(git, directory);
                break;

            case Shape.TheBaseBroughtALockedFileInCleanly:
                await MoveBaseAsync(git, origin, (LockedFiles.ListPath, LockedFilesList.Text));
                await MoveBaseAsync(git, origin, ("CLAUDE.md", "rules\n"));
                await FetchAndMergeFastForwardAsync(git, directory);
                await MoveBaseAsync(git, origin, ("docs/ADR-099.md", "a decision from the base\n"));
                await FetchAndMergeAsync(git, directory);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(shape));
        }

        // A copy rewrites this to its own origin, so the template names no reachable one.
        await git.RunAsync(directory, ["remote", "set-url", "origin", OriginPlaceholder]);

        var head = await HeadAsync(git, directory);

        Report(shape.ToString(), head);

        return new Prepared(folder.Path, parent.BaseCommit, allowCommit);
    }

    /// <summary>
    /// Adds the base branch's commits to the shape's origin, leaving the working copy's own
    /// remembered <c>origin/main</c> where it was, so a test's <c>fetch</c> is what brings them in.
    /// </summary>
    private static async Task MoveBaseAsync(
        IGitRunner git, string origin, params (string File, string Contents)[] changes)
    {
        using var clone = new TempFolder("kn-base-");

        await git.RunAsync(clone.Path, ["clone", origin, "."]);
        await ConfigureAsync(git, clone.Path);

        foreach (var (file, contents) in changes)
        {
            await WriteFileAsync(clone.Path, file, contents);
            await git.RunAsync(clone.Path, ["add", "--all"]);
            await git.RunAsync(clone.Path, ["commit", "--message", "The base branch moved"]);
        }

        await git.RunAsync(clone.Path, ["push", "origin", "HEAD:main"]);
    }

    /// <summary>Adds one base commit that changes a file and makes it executable too.</summary>
    private static async Task MoveBaseToExecutableAsync(
        IGitRunner git, string origin, string file, string contents)
    {
        using var clone = new TempFolder("kn-base-");

        await git.RunAsync(clone.Path, ["clone", origin, "."]);
        await ConfigureAsync(git, clone.Path);
        await WriteFileAsync(clone.Path, file, contents);
        await git.RunAsync(clone.Path, ["add", "--all"]);
        await git.RunAsync(clone.Path, ["update-index", "--chmod=+x", file]);
        await git.RunAsync(clone.Path, ["commit", "--message", "The base branch moved"]);
        await git.RunAsync(clone.Path, ["push", "origin", "HEAD:main"]);
    }

    private static async Task CommitAllAsync(IGitRunner git, string directory, string message)
    {
        await git.RunAsync(directory, ["add", "--all"]);
        await git.RunAsync(directory, ["commit", "--message", message]);
    }

    private static async Task FetchAndMergeFastForwardAsync(IGitRunner git, string directory)
    {
        await git.RunAsync(directory, ["fetch", "origin"]);
        await git.RunAsync(directory, ["merge", "--ff-only", "origin/main"]);
    }

    private static async Task FetchAndMergeAsync(IGitRunner git, string directory)
    {
        await git.RunAsync(directory, ["fetch", "origin"]);
        await git.RunAsync(directory, ["merge", "--no-edit", "origin/main"]);
    }

    /// <summary>
    /// Names the author locally, so the test does not depend on how this machine is configured and
    /// does not write that machine's identity into anything.
    /// </summary>
    private static async Task ConfigureAsync(IGitRunner git, string directory)
    {
        await git.RunAsync(directory, ["config", "user.name", "Prepared Test"]);
        await git.RunAsync(directory, ["config", "user.email", "tests@example.invalid"]);
    }

    private static async Task WriteFileAsync(string directory, string relativePath, string contents)
    {
        var full = System.IO.Path.Combine(directory, relativePath);

        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, contents);
    }

    private static async Task<string> HeadAsync(IGitRunner git, string directory)
    {
        var head = await git.RunAsync(directory, ["rev-parse", "HEAD"]);

        return head.StandardOutput.Trim();
    }

    private static void PointAtItsOwnOrigin(string copy)
    {
        var config = System.IO.Path.Combine(copy, "work", ".git", "config");

        // Git's config reads a backslash as an escape, so the path is written the way git writes one.
        var origin = System.IO.Path.Combine(copy, "origin.git").Replace('\\', '/');
        var contents = File.ReadAllText(config);

        if (!contents.Contains(OriginPlaceholder, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The copy's remote is not the shape's placeholder, so it cannot be pointed at its own origin: {config}");
        }

        var rewritten = contents.Replace(OriginPlaceholder, origin);

        if (rewritten.Contains(OriginPlaceholder, StringComparison.Ordinal)
            || !rewritten.Contains(origin, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The copy's remote was not pointed at its own origin: {config}");
        }

        File.WriteAllText(config, rewritten);
    }

    private static void Report(string shape, string head)
    {
        try
        {
            TestContext.Current.SendDiagnosticMessage(
                $"PreparedOriginRepository {shape} built once per process (#{++_builds}), HEAD {head[..7]}.");
        }
        catch
        {
            // Reporting is a courtesy; it must not be what fails a test.
        }
    }

    private sealed record Prepared(string Path, string BaseCommit, string? AllowCommit);
}
