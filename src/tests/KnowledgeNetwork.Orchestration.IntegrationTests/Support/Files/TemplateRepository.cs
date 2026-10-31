using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Files;

/// <summary>
/// A working copy cut from a repository built once per test process, so a test spends git only on
/// the verbs its assertion names.
/// </summary>
/// <remarks>
/// The start every real test needs (init, identity, line endings, README, first commit) is done
/// once, and each test gets a folder of its own copied from it. A copy starts no git program and
/// keeps the template's local config, which a clone would drop while adding an origin.
/// <para>
/// A shape that arranges what a test is about (a second commit, a branch, a merge, a staged
/// rename) is prepared in the same pass, so no test body repeats those verbs either.
/// </para>
/// </remarks>
internal sealed class TemplateRepository : ITestRepository, IDisposable
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static readonly object FolderLock = new();

    private static readonly Dictionary<Shape, Prepared> Templates = [];

    private static readonly List<TempFolder> TemplateFolders = [];

    private static int _builds;

    private readonly TempRepository _repository;

    static TemplateRepository()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => CleanUp();
    }

    private TemplateRepository(TempRepository repository, Prepared prepared)
    {
        _repository = repository;
        BaseCommit = prepared.BaseCommit;
        HeadCommit = prepared.HeadCommit;
    }

    /// <summary>The starts the real tests in <c>StepCommitsTests</c> need beyond a plain first commit.</summary>
    internal enum Shape
    {
        Base,
        StepsWords,
        RestorePoint,
        MergeInProgress,
        StagedRename,
    }

    public string Path => _repository.Path;

    public IGitRunner Git => _repository.Git;

    public IStepCommits Commits => _repository.Commits;

    /// <summary>The commit a test treats as its baseline, whether it measures from or restores to.</summary>
    public string BaseCommit { get; }

    /// <summary>The commit the shape's HEAD is on.</summary>
    public string HeadCommit { get; }

    public static async Task<TemplateRepository> NewAsync(Shape shape = Shape.Base)
    {
        var prepared = await PreparedAsync(shape);
        var folder = new TempFolder("kn-copy-");

        Copy(prepared.Path, folder.Path);

        return new TemplateRepository(TempRepository.Wrap(folder), prepared);
    }

    public async Task WriteAsync(string relativePath, string contents) =>
        await _repository.WriteAsync(relativePath, contents);

    public async Task<IReadOnlyDictionary<string, string>> TrailersOfHeadAsync() =>
        await _repository.TrailersOfHeadAsync();

    public async Task<IReadOnlyList<string>> TrailerKeysOfHeadAsync() =>
        await _repository.TrailerKeysOfHeadAsync();

    public async Task<string> MessageOfHeadAsync() =>
        await _repository.MessageOfHeadAsync();

    public async Task<int> CommitCountAsync() =>
        await _repository.CommitCountAsync();

    public void Dispose() => _repository.Dispose();

    private static async Task<Prepared> PreparedAsync(Shape shape)
    {
        await Gate.WaitAsync();

        try
        {
            if (Templates.TryGetValue(shape, out var ready))
            {
                return ready;
            }

            if (!Templates.TryGetValue(Shape.Base, out var baseTemplate))
            {
                baseTemplate = await BuildBaseAsync();
            }

            var prepared = shape == Shape.Base
                ? baseTemplate
                : await BuildAsync(shape, baseTemplate);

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

        KeepUntilProcessEnds(folder);

        var template = await TempRepository.PrepareAsync(folder);
        var head = await HeadAsync(template);
        var prepared = new Prepared(template.Path, head, head);

        Templates[Shape.Base] = prepared;
        Report(Shape.Base, head);

        return prepared;
    }

    private static async Task<Prepared> BuildAsync(Shape shape, Prepared baseTemplate)
    {
        var folder = new TempFolder("kn-template-");

        KeepUntilProcessEnds(folder);
        Copy(baseTemplate.Path, folder.Path);

        var template = TempRepository.Wrap(folder);
        var git = template.Git;
        var path = template.Path;
        var baseCommit = baseTemplate.BaseCommit;
        var headCommit = baseTemplate.HeadCommit;

        switch (shape)
        {
            case Shape.StepsWords:
                await template.WriteAsync(".kncode/runs/a3f21b9c/001-plan-claude.md", "a plan\n");
                await template.WriteAsync(".kncode/runs/a3f21b9c/002-edit-claude.md", "an edit\n");
                await CommitAsync(template, "The steps' words");
                headCommit = await HeadAsync(template);
                break;

            case Shape.RestorePoint:
                await template.WriteAsync(".gitignore", "ignored/\n");
                await template.WriteAsync("keep.txt", "keep\n");
                await template.WriteAsync("change.txt", "before\n");
                await CommitAsync(template, "The starting point");
                baseCommit = await HeadAsync(template);

                await template.WriteAsync("ignored/keep.bin", "ignore me\n");
                await template.WriteAsync("added.txt", "added\n");
                await template.WriteAsync("change.txt", "after\n");
                await CommitAsync(template, "Add and change");
                headCommit = await HeadAsync(template);
                break;

            case Shape.MergeInProgress:
                await git.RunAsync(path, ["checkout", "-b", "side"]);
                await template.WriteAsync("side.txt", "side\n");
                await CommitAsync(template, "Side");

                await git.RunAsync(path, ["checkout", "main"]);
                await template.WriteAsync("main.txt", "main\n");
                await CommitAsync(template, "Main");
                headCommit = await HeadAsync(template);

                await git.RunAsync(path, ["merge", "--no-commit", "--no-ff", "side"]);
                break;

            case Shape.StagedRename:
                await git.RunAsync(path, ["mv", "README.md", "GUIDE.md"]);
                break;

            case Shape.Base:
            default:
                break;
        }

        var prepared = new Prepared(path, baseCommit, headCommit);

        Report(shape, headCommit);

        return prepared;
    }

    private static async Task CommitAsync(TempRepository repository, string message)
    {
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", message]);
    }

    private static async Task<string> HeadAsync(TempRepository repository)
    {
        var head = await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"]);

        return head.StandardOutput.Trim();
    }

    /// <summary>Copies a prepared folder's files, for a template or for a test's own copy.</summary>
    internal static void Copy(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(System.IO.Path.Combine(
                destination,
                System.IO.Path.GetRelativePath(source, directory)));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            File.Copy(
                file,
                System.IO.Path.Combine(destination, System.IO.Path.GetRelativePath(source, file)));
        }
    }

    /// <summary>Keeps a prepared folder until the process ends, for every fixture that builds one.</summary>
    internal static void KeepUntilProcessEnds(TempFolder folder)
    {
        lock (FolderLock)
        {
            TemplateFolders.Add(folder);
        }
    }

    private static void Report(Shape shape, string head)
    {
        try
        {
            TestContext.Current.SendDiagnosticMessage(
                $"TemplateRepository {shape} built once per process (#{++_builds}), HEAD {head[..7]}.");
        }
        catch
        {
            // Reporting is a courtesy; it must not be what fails a test.
        }
    }

    private static void CleanUp()
    {
        lock (FolderLock)
        {
            foreach (var folder in TemplateFolders)
            {
                folder.Dispose();
            }
        }
    }

    private sealed record Prepared(string Path, string BaseCommit, string HeadCommit);
}
