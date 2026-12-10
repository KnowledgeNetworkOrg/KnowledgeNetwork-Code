using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.BranchRecord;

/// <summary>
/// The questions step commits ask git: the one bookkeeping pathspec, and the numbers read out of a
/// numstat answer.
/// </summary>
public sealed class StepCommitsTests
{
    private static readonly string[] ExceptBookkeeping = [".", ":(exclude).kncode/runs"];

    [Fact]
    public async Task AnythingChangedAsync_Always_AsksForEverythingButTheRunRecords()
    {
        var (commits, git) = Given();

        await commits.AnythingChangedAsync("somewhere");

        await git.Received(1).RunAsync(
            "somewhere",
            Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(
                new[] { "status", "--porcelain", "--" }.Concat(ExceptBookkeeping))),
            Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MeasureAsync_Always_AsksForEverythingButTheRunRecords()
    {
        var (commits, git) = Given();

        await commits.MeasureAsync("somewhere", "from", "to");

        await git.Received(1).RunAsync(
            "somewhere",
            Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(
                new[] { "diff", "--numstat", "from", "to", "--" }.Concat(ExceptBookkeeping))),
            Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DiffAsync_Always_AsksForEverythingButTheRunRecords()
    {
        var (commits, git) = Given();

        await commits.DiffAsync("somewhere", "from");

        await git.Received(1).RunAsync(
            "somewhere",
            Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(
                new[] { "diff", "from", "HEAD", "--" }.Concat(ExceptBookkeeping))),
            Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangedFilesAsync_Always_AsksForEverythingButTheRunRecords()
    {
        var (commits, git) = Given();

        await commits.ChangedFilesAsync("somewhere", "main", "abc123");

        await git.Received(1).RunAsync(
            "somewhere",
            Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(
                new[]
                {
                    "--no-optional-locks", "diff", "--name-status", "-z", "--no-renames",
                    "abc123", "HEAD", "--",
                }.Concat(ExceptBookkeeping))),
            Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangedFilesAsync_MergeBaseFound_DiffsFromIt()
    {
        var git = Substitute.For<IGitRunner>();
        git.TryRunAsync(
                "somewhere",
                Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(
                    new[] { "--no-optional-locks", "merge-base", "HEAD", "origin/main" })),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, "base123\n", ""));
        git.RunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, "", ""));

        var commits = new StepCommits(
            git, Options.Create(new WorkspaceOptions()), NullLogger<StepCommits>.Instance);

        await commits.ChangedFilesAsync("somewhere", "main", "abc123");

        await git.Received(1).TryRunAsync(
            "somewhere",
            Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(
                new[] { "--no-optional-locks", "merge-base", "HEAD", "origin/main" })),
            Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());

        await git.Received(1).RunAsync(
            "somewhere",
            Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(
                new[]
                {
                    "--no-optional-locks", "diff", "--name-status", "-z", "--no-renames",
                    "base123", "HEAD", "--",
                }.Concat(ExceptBookkeeping))),
            Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(128, "")]
    [InlineData(0, "")]
    public async Task ChangedFilesAsync_MergeBaseUnknown_DiffsFromTheStartingCommit(
        int exitCode, string output)
    {
        var git = Substitute.For<IGitRunner>();
        git.TryRunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(exitCode, output, ""));
        git.RunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, "", ""));

        var commits = new StepCommits(
            git, Options.Create(new WorkspaceOptions()), NullLogger<StepCommits>.Instance);

        await commits.ChangedFilesAsync("somewhere", "main", "abc123");

        await git.Received(1).RunAsync(
            "somewhere",
            Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(
                new[]
                {
                    "--no-optional-locks", "diff", "--name-status", "-z", "--no-renames",
                    "abc123", "HEAD", "--",
                }.Concat(ExceptBookkeeping))),
            Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangedFilesAsync_NameStatusAnswer_NamesEachFileWithItsKind()
    {
        var git = Substitute.For<IGitRunner>();
        git.TryRunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, "", ""));
        git.RunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(
                0,
                "M\0zzz.cs\0T\0src/link.cs\0A\0src/a.cs\0D\0src/z.cs\0A\0two words café \"quoted\".cs\0"
                + "M\0Z.cs\0A\0 leading.cs\0M\0trailing.cs \0",
                ""));

        var commits = new StepCommits(
            git, Options.Create(new WorkspaceOptions()), NullLogger<StepCommits>.Instance);

        var files = await commits.ChangedFilesAsync("somewhere", "main", "abc123");

        files.ShouldBe(
        [
            new ChangedFile(" leading.cs", FileChange.Added),
            new ChangedFile("Z.cs", FileChange.Changed),
            new ChangedFile("src/a.cs", FileChange.Added),
            new ChangedFile("src/link.cs", FileChange.Changed),
            new ChangedFile("src/z.cs", FileChange.Removed),
            new ChangedFile("trailing.cs ", FileChange.Changed),
            new ChangedFile("two words café \"quoted\".cs", FileChange.Added),
            new ChangedFile("zzz.cs", FileChange.Changed),
        ]);
    }

    [Fact]
    public async Task ChangedFilesAsync_GitFails_Throws()
    {
        var git = Substitute.For<IGitRunner>();
        git.TryRunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, "", ""));
        git.RunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<ProcessResult>>(_ => Task.FromException<ProcessResult>(
                new GitCommandException("git failed", GitFailure.Unknown, 1, "fatal: bad revision")));

        var commits = new StepCommits(
            git, Options.Create(new WorkspaceOptions()), NullLogger<StepCommits>.Instance);

        await Should.ThrowAsync<GitCommandException>(() =>
            commits.ChangedFilesAsync("somewhere", "main", "abc123"));
    }

    [Theory]
    [InlineData("1\t2\ta.txt\n3\t4\tb.txt\n", 2, 4, 6)]
    [InlineData("-\t-\timage.png\n", 1, 0, 0)]
    [InlineData("garbage\n3\t4\tfile.txt\n", 1, 3, 4)]
    [InlineData("1\t2\n3\t4\tfile.txt\n", 1, 3, 4)]
    public async Task MeasureAsync_NumstatAnswer_CountsFilesAndLines(
        string numstat, int files, int added, int removed)
    {
        var size = await Measure(numstat);

        size.Files.ShouldBe(files);
        size.Added.ShouldBe(added);
        size.Removed.ShouldBe(removed);
    }

    [Theory]
    [InlineData("", "no files")]
    [InlineData("1\t2\tREADME.md\n", "1 file, 1 lines added and 2 removed")]
    [InlineData(
        "1\t2\ta.txt\n3\t4\tb.txt\n5\t6\tc.txt\n",
        "3 files, 9 lines added and 12 removed")]
    public async Task MeasureAsync_NumstatAnswer_DescribesTheSizeInWords(string numstat, string described)
    {
        var size = await Measure(numstat);

        size.Describe().ShouldBe(described);
    }

    [Fact]
    public async Task MergeHistoryAsync_Always_AsksForTheSymmetricRangeWithLiteralPathsOnly()
    {
        var (commits, git) = Given();

        await commits.MergeHistoryAsync("somewhere", "first", "second", ["a.md", "b[1].md"], 6);

        await git.Received(1).RunAsync(
            "somewhere",
            Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(
                new[] { "--literal-pathspecs", "rev-list", "--left-right", "--count", "first...second" })),
            Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());

        await git.Received(1).RunAsync(
            "somewhere",
            Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(
                new[]
                {
                    "--literal-pathspecs", "-c", "core.quotepath=false",
                    "log", "--left-right", "--name-only", "--format=%m%h%x09%s", "first...second",
                    "--", "a.md", "b[1].md",
                })),
            Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MergeHistoryAsync_NoPaths_StartsNoGitAndReturnsNothing()
    {
        var (commits, git) = Given();

        var history = await commits.MergeHistoryAsync("somewhere", "first", "second", [], 6);

        history.ShouldBeSameAs(MergeHistory.Nothing);
        await git.DidNotReceive().RunAsync(
            Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MergeSideChangesAsync_NoPaths_StartsNoGitAndReturnsNothing()
    {
        var (commits, git) = Given();

        var sides = await commits.MergeSideChangesAsync("somewhere", "commit", []);

        sides.ShouldBeEmpty();
        await git.DidNotReceive().RunAsync(
            Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(
        "9\t14\n",
        "<e41b0aa\tEdit #755\n\nsrc/Reader.cs\n\n>3f2a1c9\tA base commit (#753)\n\nsrc/Reader.cs\nsrc/Writer.cs\n",
        9, 14, 1, 1,
        "e41b0aa|Edit #755|src/Reader.cs",
        "3f2a1c9|A base commit (#753)|src/Reader.cs,src/Writer.cs")]
    [InlineData(
        "1\t0\n",
        "<abc123\tFix #12\tstill the reader\n\nREADME.md\n",
        1, 0, 1, 0,
        "abc123|Fix #12\tstill the reader|README.md",
        "")]
    [InlineData(
        "1\t0\n",
        "<abc123\tEdit\r\n\r\na[1].md\r\n",
        1, 0, 1, 0,
        "abc123|Edit|a[1].md",
        "")]
    [InlineData(
        "1\t1\n",
        "<abc123\tA merge\n\n>def456\tAnother\n\nREADME.md\n",
        1, 1, 1, 1,
        "abc123|A merge|",
        "def456|Another|README.md")]
    [InlineData("3\t4\n", "", 3, 4, 0, 0, "", "")]
    public async Task MergeHistoryAsync_LogAnswer_ReadsEachCommitsSideSubjectAndFiles(
        string counts,
        string log,
        int firstCommits,
        int secondCommits,
        int firstTouching,
        int secondTouching,
        string first,
        string second)
    {
        var (commits, _) = Given(counts, log);

        var history = await commits.MergeHistoryAsync(
            "somewhere", "first", "second", ["src/Reader.cs"], 6);

        history.First.Commits.ShouldBe(firstCommits);
        history.First.Touching.ShouldBe(firstTouching);
        Describe(history.First).ShouldBe(first);
        history.Second.Commits.ShouldBe(secondCommits);
        history.Second.Touching.ShouldBe(secondTouching);
        Describe(history.Second).ShouldBe(second);
    }

    [Fact]
    public async Task MergeHistoryAsync_MoreCommitsThanWanted_KeepsTheNewestAndCountsAll()
    {
        var log = string.Join(
            "\n\n",
            Enumerable.Range(1, 8).Select(at => $"<first{at}\tRun change {at}\n\nsrc/Reader.cs"))
            + "\n\n"
            + string.Join(
                "\n\n",
                Enumerable.Range(1, 3).Select(at => $">base{at}\tBase change {at}\n\nsrc/Reader.cs"));

        var (commits, _) = Given("8\t3\n", log);

        var history = await commits.MergeHistoryAsync(
            "somewhere", "first", "second", ["src/Reader.cs"], 2);

        history.First.Commits.ShouldBe(8);
        history.First.Touching.ShouldBe(8);
        history.First.Newest.Select(commit => commit.Id).ShouldBe(["first1", "first2"]);
        history.Second.Commits.ShouldBe(3);
        history.Second.Touching.ShouldBe(3);
        history.Second.Newest.Select(commit => commit.Id).ShouldBe(["base1", "base2"]);
    }

    [Fact]
    public async Task MergeHistoryAsync_GitFails_Throws()
    {
        var git = Substitute.For<IGitRunner>();
        git.RunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<ProcessResult>>(_ => Task.FromException<ProcessResult>(
                new GitCommandException("git failed", GitFailure.Unknown, 1, "fatal: bad revision")));

        var commits = new StepCommits(
            git, Options.Create(new WorkspaceOptions()), NullLogger<StepCommits>.Instance);

        await Should.ThrowAsync<GitCommandException>(() => commits.MergeHistoryAsync(
            "somewhere", "first", "second", ["src/Reader.cs"], 6));
    }

    private static string Describe(MergeSideHistory side) =>
        string.Join(";", side.Newest.Select(commit =>
            $"{commit.Id}|{commit.Subject}|{string.Join(",", commit.Paths)}"));

    private static (StepCommits Commits, IGitRunner Git) Given(string counts, string log)
    {
        var git = Substitute.For<IGitRunner>();
        git.RunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<IReadOnlyList<string>>(1).Contains("rev-list")
                ? new ProcessResult(0, counts, "")
                : new ProcessResult(0, log, ""));

        return (new StepCommits(git, Options.Create(new WorkspaceOptions()), NullLogger<StepCommits>.Instance), git);
    }

    private static async Task<DiffSize> Measure(string numstat)
    {
        var git = Substitute.For<IGitRunner>();
        git.RunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, numstat, ""));

        var commits = new StepCommits(
            git, Options.Create(new WorkspaceOptions()), NullLogger<StepCommits>.Instance);

        return await commits.MeasureAsync("somewhere", "from", "to");
    }

    private static (StepCommits Commits, IGitRunner Git) Given()
    {
        var git = Substitute.For<IGitRunner>();
        git.RunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, "", ""));
        git.TryRunAsync(
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, "", ""));

        return (new StepCommits(git, Options.Create(new WorkspaceOptions()), NullLogger<StepCommits>.Instance), git);
    }
}
