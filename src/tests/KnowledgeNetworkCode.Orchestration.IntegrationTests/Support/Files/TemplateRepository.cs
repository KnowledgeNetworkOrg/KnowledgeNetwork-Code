using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Files;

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
/// rename) is prepared in the same pass, so no test body repeats those verbs either. A shape is
/// copied from the shape it extends, so a start several shapes share is built only once.
/// </para>
/// <para>
/// The build runs git with no counting wrapper, so its programs are reported as unattributed
/// rather than charged to whichever test asked for the shape first; that keeps a launch check
/// from failing on an accident of test order.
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
        EarlierCommit = prepared.EarlierCommit;
        AllowCommit = prepared.AllowCommit;
    }

    /// <summary>
    /// The starts the real tests in <c>StepCommitsTests</c> and <c>LockedFilesGuardTests</c> need
    /// beyond a plain first commit.
    /// </summary>
    internal enum Shape
    {
        Base,
        StepsWords,
        RestorePoint,
        MergeInProgress,

        /// <summary>
        /// A merge left open on <c>README.md</c>, with the base's side on the branch merged in and
        /// the run's on <c>main</c>.
        /// </summary>
        MergeLeftTheReadmeInConflict,

        StagedRename,

        /// <summary>The list and <c>CLAUDE.md</c> committed, nothing more.</summary>
        Listed,

        /// <summary>
        /// A base merge left open that brings the list's files in cleanly, renames one of them, and
        /// leaves one free file in conflict.
        /// </summary>
        MergeBroughtTheLockedFilesInCleanly,

        /// <summary>A base merge left open that leaves <c>CLAUDE.md</c> itself in conflict.</summary>
        MergeLeftTheLockedFileInConflict,

        /// <summary>A step's commit that changed only <c>CLAUDE.md</c>.</summary>
        StepChangedTheLockedFile,

        /// <summary>A step's commit that changed <c>CLAUDE.md</c> and one free file.</summary>
        StepChangedTheLockedFileAndAFreeFile,

        /// <summary>A failed edit committed: <c>src/Reader.cs</c> half written.</summary>
        FailedEditCommitted,

        /// <summary>
        /// The run's record committed, for a step that only scribbles on it. The path is that of
        /// <c>RunBuilder.Usual()</c>'s run, id <c>a3f21b9c</c>.
        /// </summary>
        RunRecordCommitted,

        /// <summary>
        /// The journey review's words and the run's record committed, as they stand before a second
        /// reviewer runs. The paths are those of <c>TempRun</c>'s run, id <c>aaaaaaaa</c>, with the
        /// review at step 4 by <c>claude</c>; the test checks both exist before it uses them.
        /// </summary>
        ReviewWordsAndRecordCommitted,

        /// <summary>A step's change to <c>CLAUDE.md</c>, then a later step's own file committed.</summary>
        ALaterStepFailedAfterAHeldChange,

        /// <summary>A step's commit that changed <c>CLAUDE.md</c> and added <c>docs/ADR-014.md</c>.</summary>
        StepChangedTheLockedFileAndAddedADR014,

        /// <summary>
        /// A step's commit that changed <c>CLAUDE.md</c>, added <c>docs/ADR-014-new.md</c>, and wrote
        /// a free file.
        /// </summary>
        StepChangedTheLockedFileAndAddedADR014New,

        /// <summary><c>CLAUDE.md</c> allowed with a text of its own.</summary>
        Allowed,

        /// <summary><c>CLAUDE.md</c> allowed as the exact bytes that carry a byte-order mark.</summary>
        AllowedWithAByteOrderMark,

        /// <summary>An Allow of <c>CLAUDE.md</c>, then another commit that changed it again.</summary>
        ChangedAfterAnAllow,

        /// <summary>A commit that changed only <c>CLAUDE.md</c>'s executable bit.</summary>
        ModeChangedAlone,

        /// <summary>The rules as bytes that are not text, then a step's commit that rewrote them.</summary>
        RulesThatAreNotText,

        /// <summary>Two versions of the rules that decode to the same text, the second a step's.</summary>
        RulesThatDifferOnlyWhereTextDecodingHidesIt,

        /// <summary>A list that names only <c>start.cmd</c>, and a step's commit that changed it.</summary>
        AListThatNamesOnlyAFileAndAStepChangedIt,
    }

    public string Path => _repository.Path;

    public IGitRunner Git => _repository.Git;

    public IStepCommits Commits => _repository.Commits;

    /// <summary>The commit a test treats as its baseline, whether it measures from or restores to.</summary>
    public string BaseCommit { get; }

    /// <summary>The commit the shape's HEAD is on.</summary>
    public string HeadCommit { get; }

    /// <summary>The earlier step's commit a later shape sits on top of.</summary>
    public string? EarlierCommit { get; }

    /// <summary>The commit an Allow named, where a later commit sits on top of it.</summary>
    public string? AllowCommit { get; }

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

        if (shape == Shape.Base)
        {
            return await BuildBaseAsync();
        }

        var parent = await PreparedUnderLockAsync(ParentOf(shape));
        var prepared = await BuildAsync(shape, parent);

        Templates[shape] = prepared;

        return prepared;
    }

    /// <summary>The shape each one is copied from, before its own tail is arranged.</summary>
    private static Shape ParentOf(Shape shape) => shape switch
    {
        Shape.StepsWords or Shape.RestorePoint or Shape.MergeInProgress or Shape.StagedRename
            or Shape.MergeLeftTheReadmeInConflict
            or Shape.Listed or Shape.AListThatNamesOnlyAFileAndAStepChangedIt
            or Shape.FailedEditCommitted or Shape.RunRecordCommitted
            or Shape.ReviewWordsAndRecordCommitted => Shape.Base,
        Shape.ChangedAfterAnAllow => Shape.Allowed,
        Shape.ALaterStepFailedAfterAHeldChange => Shape.StepChangedTheLockedFile,
        _ => Shape.Listed,
    };

    private static async Task<Prepared> BuildBaseAsync()
    {
        var folder = new TempFolder("kn-template-");

        KeepUntilProcessEnds(folder);

        var template = await TempRepository.PrepareAsync(folder, RealGitRunnerBuilder.BuildUncounted());
        var head = await HeadAsync(template);
        var prepared = new Prepared(template.Path, head, head, null, null);

        Templates[Shape.Base] = prepared;
        Report(Shape.Base, head);

        return prepared;
    }

    private static async Task<Prepared> BuildAsync(Shape shape, Prepared parent)
    {
        var folder = new TempFolder("kn-template-");

        KeepUntilProcessEnds(folder);
        Copy(parent.Path, folder.Path);

        var template = TempRepository.Wrap(folder, RealGitRunnerBuilder.BuildUncounted());
        var git = template.Git;
        var path = template.Path;
        var baseCommit = parent.BaseCommit;
        var headCommit = parent.HeadCommit;
        string? allowCommit = null;
        string? earlierCommit = null;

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

            case Shape.MergeLeftTheReadmeInConflict:
                await git.RunAsync(path, ["checkout", "-b", "side"]);
                await template.WriteAsync("README.md", "base\n");
                await CommitAsync(template, "Base");

                await git.RunAsync(path, ["checkout", "main"]);
                await template.WriteAsync("README.md", "run\n");
                await CommitAsync(template, "Run");
                headCommit = await HeadAsync(template);

                var conflict = await git.TryRunAsync(path, ["merge", "--no-commit", "--no-ff", "side"]);

                conflict.Succeeded.ShouldBeFalse("the two branches were expected to conflict");
                // A merge that failed for any other reason also exits non-zero, and the tests that
                // start here would then run on an ordinary commit and read the wrong thing quietly.
                var unmerged = await git.RunAsync(path, ["ls-files", "--unmerged", "README.md"]);

                unmerged.StandardOutput.ShouldContain("README.md");
                break;

            case Shape.StagedRename:
                await git.RunAsync(path, ["mv", "README.md", "GUIDE.md"]);
                break;

            case Shape.Listed:
                await template.WriteAsync(LockedFiles.ListPath, LockedFilesList.Text);
                await template.WriteAsync("CLAUDE.md", "rules\n");
                await CommitAsync(template, "The list");
                baseCommit = await HeadAsync(template);
                headCommit = baseCommit;
                break;

            case Shape.MergeBroughtTheLockedFilesInCleanly:
                await template.WriteAsync("docs/ADR-001-old.md", "a decision\n");
                await CommitAsync(template, "An ADR");
                await git.RunAsync(path, ["checkout", "-b", "run"]);
                await template.WriteAsync("src/reader.cs", "code\n");
                await template.WriteAsync("src/conflict.cs", "the run's\n");
                await CommitAsync(template, "The run's step");
                baseCommit = await HeadAsync(template);

                await git.RunAsync(path, ["checkout", "main"]);
                await git.RunAsync(path, ["mv", "docs/ADR-001-old.md", "docs/ADR-001-new.md"]);
                await template.WriteAsync("CLAUDE.md", "rules, from the base\n");
                await template.WriteAsync("src/conflict.cs", "the base's\n");
                await CommitAsync(template, "The base moves on");
                await git.RunAsync(path, ["checkout", "run"]);
                await git.TryRunAsync(path, ["merge", "--no-edit", "main"]);
                headCommit = baseCommit;
                break;

            case Shape.MergeLeftTheLockedFileInConflict:
                await git.RunAsync(path, ["checkout", "-b", "run"]);
                await template.WriteAsync("CLAUDE.md", "rules, the run's\n");
                await CommitAsync(template, "The run's step");
                baseCommit = await HeadAsync(template);

                await git.RunAsync(path, ["checkout", "main"]);
                await template.WriteAsync("CLAUDE.md", "rules, the base's\n");
                await CommitAsync(template, "The base moves on");
                await git.RunAsync(path, ["checkout", "run"]);
                await git.TryRunAsync(path, ["merge", "--no-edit", "main"]);
                headCommit = baseCommit;
                break;

            case Shape.StepChangedTheLockedFile:
                await template.WriteAsync("CLAUDE.md", "rules, rewritten\n");
                await CommitAsync(template, "A step's change");
                headCommit = await HeadAsync(template);
                break;

            case Shape.StepChangedTheLockedFileAndAFreeFile:
                await template.WriteAsync("CLAUDE.md", "rules, rewritten\n");
                await template.WriteAsync("src/reader.cs", "code\n");
                await CommitAsync(template, "A step's change");
                headCommit = await HeadAsync(template);
                break;

            case Shape.FailedEditCommitted:
                await template.WriteAsync("src/Reader.cs", "half written\n");
                await CommitAsync(template, "Failed to change #31 — The agent steps");
                headCommit = await HeadAsync(template);
                break;

            case Shape.RunRecordCommitted:
                await template.WriteAsync(".kncode/runs/a3f21b9c.md", "the whole page\n");
                await CommitAsync(template, "The run's record");
                headCommit = await HeadAsync(template);
                break;

            case Shape.ReviewWordsAndRecordCommitted:
                await template.WriteAsync(".kncode/runs/aaaaaaaa/004-review-claude.md", "the partner's words\n");
                await template.WriteAsync(".kncode/runs/aaaaaaaa.md", "the whole page\n");
                await CommitAsync(template, "Review #31");
                headCommit = await HeadAsync(template);
                break;

            case Shape.ALaterStepFailedAfterAHeldChange:
                await template.WriteAsync("src/Later.cs", "the failed step's own file\n");
                await CommitAsync(template, "The failed check's own change");
                headCommit = await HeadAsync(template);
                earlierCommit = parent.HeadCommit;
                break;

            case Shape.StepChangedTheLockedFileAndAddedADR014:
                await template.WriteAsync("CLAUDE.md", "rules, rewritten\n");
                await template.WriteAsync("docs/ADR-014.md", "a new decision\n");
                await CommitAsync(template, "A step's change");
                headCommit = await HeadAsync(template);
                break;

            case Shape.StepChangedTheLockedFileAndAddedADR014New:
                await template.WriteAsync("CLAUDE.md", "rules, rewritten\n");
                await template.WriteAsync("docs/ADR-014-new.md", "a new decision\n");
                await template.WriteAsync("src/reader.cs", "code\n");
                await CommitAsync(template, "A step's change");
                headCommit = await HeadAsync(template);
                break;

            case Shape.Allowed:
                await template.WriteAsync("CLAUDE.md", "rules, allowed\n");
                await CommitAsync(template, "Approve");
                headCommit = await HeadAsync(template);
                break;

            case Shape.AllowedWithAByteOrderMark:
                byte[] allowedBytes = [0xEF, 0xBB, 0xBF, (byte)'r', (byte)'u', (byte)'l', (byte)'e', (byte)'s', 0x0A];

                await File.WriteAllBytesAsync(System.IO.Path.Combine(path, "CLAUDE.md"), allowedBytes);
                await CommitAsync(template, "Approve");
                headCommit = await HeadAsync(template);
                break;

            case Shape.ChangedAfterAnAllow:
                await template.WriteAsync("CLAUDE.md", "rules, changed after the allow\n");
                await CommitAsync(template, "A later change");
                headCommit = await HeadAsync(template);
                allowCommit = parent.HeadCommit;
                break;

            case Shape.ModeChangedAlone:
                await git.RunAsync(path, ["update-index", "--chmod=+x", "CLAUDE.md"]);
                await CommitAsync(template, "Only the executable bit");
                headCommit = await HeadAsync(template);
                break;

            case Shape.RulesThatAreNotText:
                byte[] rules = [0xEF, 0xBB, 0xBF, (byte)'r', (byte)'u', (byte)'l', (byte)'e', (byte)'s', 0xFF, 0xFE, 0x00, 0x0A];

                await File.WriteAllBytesAsync(System.IO.Path.Combine(path, "CLAUDE.md"), rules);
                await CommitAsync(template, "Rules that are not text");
                baseCommit = await HeadAsync(template);

                await template.WriteAsync("CLAUDE.md", "rules, rewritten\n");
                await CommitAsync(template, "A step's change");
                headCommit = await HeadAsync(template);
                break;

            case Shape.RulesThatDifferOnlyWhereTextDecodingHidesIt:
                await File.WriteAllBytesAsync(
                    System.IO.Path.Combine(path, "CLAUDE.md"),
                    [0xEF, 0xBB, 0xBF, (byte)'a', 0xFF, 0x0A]);
                await CommitAsync(template, "Rules with a mark");
                baseCommit = await HeadAsync(template);

                await File.WriteAllBytesAsync(
                    System.IO.Path.Combine(path, "CLAUDE.md"),
                    [(byte)'a', 0xFE, 0x0A]);
                await CommitAsync(template, "A step's change");
                headCommit = await HeadAsync(template);
                break;

            case Shape.AListThatNamesOnlyAFileAndAStepChangedIt:
                await template.WriteAsync(LockedFiles.ListPath, "[named by the card]\nstart.cmd\n");
                await CommitAsync(template, "The list");
                baseCommit = await HeadAsync(template);

                await template.WriteAsync("start.cmd", "echo faster\n");
                await CommitAsync(template, "A step's change");
                headCommit = await HeadAsync(template);
                break;

            case Shape.Base:
            default:
                break;
        }

        var prepared = new Prepared(path, baseCommit, headCommit, allowCommit, earlierCommit);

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

    private sealed record Prepared(
        string Path,
        string BaseCommit,
        string HeadCommit,
        string? AllowCommit,
        string? EarlierCommit);
}
