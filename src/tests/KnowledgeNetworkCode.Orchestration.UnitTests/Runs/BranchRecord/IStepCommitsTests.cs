using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.BranchRecord;

/// <summary>A member of <see cref="DelegatingStepCommits"/> that a stand-in does not change still reaches the commits it wraps.</summary>
public sealed class IStepCommitsTests
{
    // Not the default token, so a member that drops the token is seen.
    private static readonly CancellationToken Token = new CancellationTokenSource().Token;

    [Fact]
    public async Task HeadAsync_NotOverridden_PassesToInner()
    {
        var inner = Substitute.For<IStepCommits>();
        inner.HeadAsync("somewhere", Token).Returns("HEAD");

        var commits = new PassThrough(inner);

        (await commits.HeadAsync("somewhere", Token)).ShouldBe("HEAD");
        await inner.Received(1).HeadAsync("somewhere", Token);
    }

    [Fact]
    public async Task AnythingChangedAsync_NotOverridden_PassesToInner()
    {
        var inner = Substitute.For<IStepCommits>();
        inner.AnythingChangedAsync("somewhere", Token).Returns(true);

        var commits = new PassThrough(inner);

        (await commits.AnythingChangedAsync("somewhere", Token)).ShouldBeTrue();
        await inner.Received(1).AnythingChangedAsync("somewhere", Token);
    }

    [Fact]
    public async Task ChangedPathsAsync_NotOverridden_PassesToInner()
    {
        IReadOnlyList<string> paths = ["src/Reader.cs"];
        var inner = Substitute.For<IStepCommits>();
        inner.ChangedPathsAsync("somewhere", Token).Returns(paths);

        var commits = new PassThrough(inner);

        (await commits.ChangedPathsAsync("somewhere", Token)).ShouldBeSameAs(paths);
        await inner.Received(1).ChangedPathsAsync("somewhere", Token);
    }

    [Fact]
    public async Task ChangedFilesAsync_NotOverridden_PassesToInner()
    {
        IReadOnlyList<ChangedFile> files = [new ChangedFile("src/Reader.cs", FileChange.Changed)];
        var inner = Substitute.For<IStepCommits>();
        inner.ChangedFilesAsync("somewhere", "main", "9f3b0cb", Token).Returns(files);

        var commits = new PassThrough(inner);

        (await commits.ChangedFilesAsync("somewhere", "main", "9f3b0cb", Token)).ShouldBeSameAs(files);
        await inner.Received(1).ChangedFilesAsync("somewhere", "main", "9f3b0cb", Token);
    }

    [Fact]
    public async Task MeasureAsync_NotOverridden_PassesToInner()
    {
        var size = new DiffSize(3, 10, 2);
        var inner = Substitute.For<IStepCommits>();
        inner.MeasureAsync("somewhere", "9f3b0cb", "a1b2c3d", Token).Returns(size);

        var commits = new PassThrough(inner);

        (await commits.MeasureAsync("somewhere", "9f3b0cb", "a1b2c3d", Token)).ShouldBe(size);
        await inner.Received(1).MeasureAsync("somewhere", "9f3b0cb", "a1b2c3d", Token);
    }

    [Fact]
    public async Task DiffAsync_NotOverridden_PassesToInner()
    {
        var inner = Substitute.For<IStepCommits>();
        inner.DiffAsync("somewhere", "9f3b0cb", Token).Returns("+one");

        var commits = new PassThrough(inner);

        (await commits.DiffAsync("somewhere", "9f3b0cb", Token)).ShouldBe("+one");
        await inner.Received(1).DiffAsync("somewhere", "9f3b0cb", Token);
    }

    [Fact]
    public async Task CommitChangeAsync_NotOverridden_PassesToInner()
    {
        var inner = Substitute.For<IStepCommits>();
        inner.CommitChangeAsync("somewhere", "9f3b0cb", Token).Returns("+one");

        var commits = new PassThrough(inner);

        (await commits.CommitChangeAsync("somewhere", "9f3b0cb", Token)).ShouldBe("+one");
        await inner.Received(1).CommitChangeAsync("somewhere", "9f3b0cb", Token);
    }

    [Fact]
    public async Task MergeSideChangesAsync_NotOverridden_PassesToInner()
    {
        IReadOnlyList<string> paths = ["README.md"];
        IReadOnlyList<string> sides = ["+one"];
        var inner = Substitute.For<IStepCommits>();
        inner.MergeSideChangesAsync("somewhere", "9f3b0cb", paths, Token).Returns(sides);

        var commits = new PassThrough(inner);

        (await commits.MergeSideChangesAsync("somewhere", "9f3b0cb", paths, Token)).ShouldBeSameAs(sides);
        await inner.Received(1).MergeSideChangesAsync("somewhere", "9f3b0cb", paths, Token);
    }

    [Fact]
    public async Task MergeHistoryAsync_NotOverridden_PassesToInner()
    {
        IReadOnlyList<string> paths = ["README.md"];
        var history = new MergeHistory(
            new MergeSideHistory(1, 1, [new HistoryCommit("9f3b0cb", "Edit #31", paths)]),
            MergeHistory.Nothing.Second);
        var inner = Substitute.For<IStepCommits>();
        inner.MergeHistoryAsync("somewhere", "HEAD", "MERGE_HEAD", paths, 6, Token).Returns(history);

        var commits = new PassThrough(inner);

        (await commits.MergeHistoryAsync("somewhere", "HEAD", "MERGE_HEAD", paths, 6, Token))
            .ShouldBeSameAs(history);
        await inner.Received(1).MergeHistoryAsync("somewhere", "HEAD", "MERGE_HEAD", paths, 6, Token);
    }

    [Fact]
    public async Task FileAsync_NotOverridden_PassesToInner()
    {
        var inner = Substitute.For<IStepCommits>();
        inner.FileAsync("somewhere", "9f3b0cb", "src/Reader.cs", Token).Returns("one\n");

        var commits = new PassThrough(inner);

        (await commits.FileAsync("somewhere", "9f3b0cb", "src/Reader.cs", Token)).ShouldBe("one\n");
        await inner.Received(1).FileAsync("somewhere", "9f3b0cb", "src/Reader.cs", Token);
    }

    [Fact]
    public async Task WriteAsync_NotOverridden_PassesToInner()
    {
        var request = new StepCommitRequest { Directory = "somewhere", Subject = "Plan" };
        var inner = Substitute.For<IStepCommits>();
        inner.WriteAsync(request, Token).Returns("a1b2c3d");

        var commits = new PassThrough(inner);

        (await commits.WriteAsync(request, Token)).ShouldBe("a1b2c3d");
        await inner.Received(1).WriteAsync(request, Token);
    }

    [Fact]
    public async Task RestoreAsync_NotOverridden_PassesToInner()
    {
        var inner = Substitute.For<IStepCommits>();

        var commits = new PassThrough(inner);

        await commits.RestoreAsync("somewhere", "9f3b0cb", Token);

        await inner.Received(1).RestoreAsync("somewhere", "9f3b0cb", Token);
    }

    [Fact]
    public async Task RestoreFilesAsync_NotOverridden_PassesToInner()
    {
        IReadOnlyList<string> paths = ["a.md", "b.md"];
        var inner = Substitute.For<IStepCommits>();

        var commits = new PassThrough(inner);

        await commits.RestoreFilesAsync("somewhere", "9f3b0cb", paths, Token);

        await inner.Received(1).RestoreFilesAsync("somewhere", "9f3b0cb", paths, Token);
    }

    [Fact]
    public async Task PushOrThrowAsync_NotOverridden_PassesToInner()
    {
        var inner = Substitute.For<IStepCommits>();

        var commits = new PassThrough(inner);

        await commits.PushOrThrowAsync("somewhere", "run/31-the-agent-steps-0badcafe", Token);

        await inner.Received(1).PushOrThrowAsync("somewhere", "run/31-the-agent-steps-0badcafe", Token);
    }

    [Fact]
    public async Task PushAsync_NotOverridden_PassesToInner()
    {
        var inner = Substitute.For<IStepCommits>();
        inner.PushAsync("somewhere", "run/31-the-agent-steps-0badcafe", Token).Returns(true);

        var commits = new PassThrough(inner);

        (await commits.PushAsync("somewhere", "run/31-the-agent-steps-0badcafe", Token)).ShouldBeTrue();
        await inner.Received(1).PushAsync("somewhere", "run/31-the-agent-steps-0badcafe", Token);
    }

    private sealed class PassThrough(IStepCommits inner) : DelegatingStepCommits(inner);
}
