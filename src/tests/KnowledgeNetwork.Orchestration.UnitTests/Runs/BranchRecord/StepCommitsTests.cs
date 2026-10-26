using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.BranchRecord;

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
