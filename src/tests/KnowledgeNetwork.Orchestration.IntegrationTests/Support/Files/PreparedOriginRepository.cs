using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Files;

/// <summary>
/// A bare origin with a working copy arranged the way a run's is, built once per test process in
/// named shapes, so a test spends git only on the verbs its assertion names.
/// </summary>
/// <remarks>
/// Every shape starts the same way: a bare origin with a first commit, a clone of it on the run
/// branch with one commit of the run's own, and the origin's <c>main</c> one commit further on
/// than the copy remembers, so the test's own <c>fetch</c> brings real objects. No merge is open;
/// opening it is what the tests that use this are about.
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

    private PreparedOriginRepository(TempFolder folder, string directory, IGitRunner git, string baseCommit)
    {
        _folder = folder;
        Directory = directory;
        Git = git;
        BaseCommit = baseCommit;
    }

    /// <summary>The starts the Resolve and base-merge tests need beyond a plain first commit.</summary>
    internal enum Shape
    {
        /// <summary>Both sides changed <c>README.md</c>, so the merge conflicts.</summary>
        BaseChangedTheSameLine,

        /// <summary>Each side changed a file of its own, so the merge is clean.</summary>
        BaseChangedDifferentFiles,

        /// <summary>
        /// Both sides changed <c>README.md</c>, and the base added <c>their-file.txt</c> in a second
        /// commit, so the merge conflicts and brings a file in with it.
        /// </summary>
        BaseChangedTheSameLineAndAddedAFile,
    }

    /// <summary>The working copy a run would have been given.</summary>
    public string Directory { get; }

    public string Path => Directory;

    public IGitRunner Git { get; }

    public IStepCommits Commits =>
        new StepCommits(Git, Options.Create(new WorkspaceOptions()), NullLogger<StepCommits>.Instance);

    /// <summary>The branch the working copy is on.</summary>
    public string Branch => BranchName;

    /// <summary>The commit the run's branch was cut from.</summary>
    public string BaseCommit { get; }

    public static async Task<PreparedOriginRepository> NewAsync(Shape shape)
    {
        var prepared = await PreparedAsync(shape);
        var folder = new TempFolder("kn-copy-");

        TemplateRepository.Copy(prepared.Path, folder.Path);
        PointAtItsOwnOrigin(folder.Path);

        return new PreparedOriginRepository(
            folder,
            System.IO.Path.Combine(folder.Path, "work"),
            RealGitRunnerBuilder.Build(),
            prepared.BaseCommit);
    }

    public async Task WriteAsync(string relativePath, string contents)
    {
        await WriteFileAsync(Directory, relativePath, contents);
    }

    public void Dispose() => _folder.Dispose();

    private static async Task<Prepared> PreparedAsync(Shape shape)
    {
        await Gate.WaitAsync();

        try
        {
            if (Templates.TryGetValue(shape, out var ready))
            {
                return ready;
            }

            _base ??= await BuildBaseAsync();

            var prepared = await BuildAsync(shape, _base);

            Templates[shape] = prepared;

            return prepared;
        }
        finally
        {
            Gate.Release();
        }
    }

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
        var prepared = new Prepared(folder.Path, head);

        Report("Base", head);

        return prepared;
    }

    private static async Task<Prepared> BuildAsync(Shape shape, Prepared baseTemplate)
    {
        var folder = new TempFolder("kn-template-");

        TemplateRepository.KeepUntilProcessEnds(folder);
        TemplateRepository.Copy(baseTemplate.Path, folder.Path);

        var git = RealGitRunnerBuilder.BuildUncounted();
        var origin = System.IO.Path.Combine(folder.Path, "origin.git");
        var directory = System.IO.Path.Combine(folder.Path, "work");

        await git.RunAsync(folder.Path, ["clone", origin, directory]);
        await git.RunAsync(directory, ["remote", "set-url", "origin", OriginPlaceholder]);
        await ConfigureAsync(git, directory);
        await git.RunAsync(directory, ["checkout", "-b", BranchName]);

        var (file, contents) = shape switch
        {
            Shape.BaseChangedTheSameLine => ("README.md", "ours\n"),
            Shape.BaseChangedDifferentFiles => ("our-file.txt", "ours\n"),
            Shape.BaseChangedTheSameLineAndAddedAFile => ("README.md", "ours\n"),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        await WriteFileAsync(directory, file, contents);
        await git.RunAsync(directory, ["add", "--all"]);
        await git.RunAsync(directory, ["commit", "--message", "Change #31"]);

        await MoveBaseAsync(git, origin, shape);

        var head = await HeadAsync(git, directory);

        Report(shape.ToString(), head);

        return new Prepared(folder.Path, baseTemplate.BaseCommit);
    }

    /// <summary>
    /// Adds the base branch's commits to the shape's origin, leaving the working copy's own
    /// remembered <c>origin/main</c> where it was, so a test's <c>fetch</c> is what brings them in.
    /// </summary>
    private static async Task MoveBaseAsync(IGitRunner git, string origin, Shape shape)
    {
        using var clone = new TempFolder("kn-base-");

        await git.RunAsync(clone.Path, ["clone", origin, "."]);
        await ConfigureAsync(git, clone.Path);

        foreach (var (file, contents) in BaseChanges(shape))
        {
            await WriteFileAsync(clone.Path, file, contents);
            await git.RunAsync(clone.Path, ["add", "--all"]);
            await git.RunAsync(clone.Path, ["commit", "--message", "The base branch moved"]);
        }

        await git.RunAsync(clone.Path, ["push", "origin", "HEAD:main"]);
    }

    private static (string File, string Contents)[] BaseChanges(Shape shape) => shape switch
    {
        Shape.BaseChangedTheSameLine => [("README.md", "theirs\n")],
        Shape.BaseChangedDifferentFiles => [("their-file.txt", "theirs\n")],
        Shape.BaseChangedTheSameLineAndAddedAFile =>
            [("README.md", "theirs\n"), ("their-file.txt", "theirs\n")],
        _ => throw new ArgumentOutOfRangeException(nameof(shape)),
    };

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

    private sealed record Prepared(string Path, string BaseCommit);
}
