using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.PullRequestText;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.TestSupport.Builders;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.Coordination;

public sealed class ReviewCommentPostingTests
{
    [Fact]
    public async Task PostAsync_ARunWithNoRecord_PostsOneCommentAndRecordsItsAddress()
    {
        var run = BlockRun();
        var (runs, posted) = Store(run);
        var pullRequests = Substitute.For<IPullRequestClient>();
        pullRequests.PostCommentAsync(run.Repository, 50, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns("https://github.com/someone/some-repo/pull/50#issuecomment-1");

        await Poster(runs, pullRequests).PostAsync(run.Id, run, CancellationToken.None);

        await pullRequests.Received(1).PostCommentAsync(
            run.Repository, 50, Arg.Any<string>(), Arg.Any<CancellationToken>());
        posted().ReviewComment.ShouldNotBeNull();
        posted().ReviewComment!.State.ShouldBe(ReviewCommentState.Posted);
        posted().ReviewComment!.Url.ShouldBe("https://github.com/someone/some-repo/pull/50#issuecomment-1");
    }

    [Fact]
    public async Task PostAsync_ARecordThatSaysAboutToPost_PostsNothing()
    {
        var run = BlockRun() with { ReviewComment = ReviewComment.AboutToPost };
        var (runs, posted) = Store(run);
        var pullRequests = Substitute.For<IPullRequestClient>();

        await Poster(runs, pullRequests).PostAsync(run.Id, run, CancellationToken.None);

        await pullRequests.DidNotReceiveWithAnyArgs()
            .PostCommentAsync(default!, default, default!, default);
        posted().ReviewComment.ShouldBe(ReviewComment.AboutToPost);
    }

    [Fact]
    public async Task PostAsync_ARecordThatSaysPosted_PostsNothing()
    {
        var run = BlockRun() with { ReviewComment = ReviewComment.Posted("https://github.com/someone/some-repo/pull/50#issuecomment-1") };
        var (runs, _) = Store(run);
        var pullRequests = Substitute.For<IPullRequestClient>();

        await Poster(runs, pullRequests).PostAsync(run.Id, run, CancellationToken.None);

        await pullRequests.DidNotReceiveWithAnyArgs()
            .PostCommentAsync(default!, default, default!, default);
    }

    [Fact]
    public async Task PostAsync_ARefusedPost_RecordsAFailureAndDoesNotThrow()
    {
        var run = BlockRun();
        var (runs, posted) = Store(run);
        var pullRequests = Substitute.For<IPullRequestClient>();
        pullRequests.PostCommentAsync(run.Repository, 50, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new GitHubCliException("GitHub said no.")));

        await Should.NotThrowAsync(
            () => Poster(runs, pullRequests).PostAsync(run.Id, run, CancellationToken.None));

        posted().ReviewComment.ShouldNotBeNull();
        posted().ReviewComment!.State.ShouldBe(ReviewCommentState.Failed);
        posted().ReviewComment!.Failure.ShouldNotBeNull().ShouldContain("GitHub said no.", Case.Sensitive);
    }

    [Fact]
    public async Task PostAsync_AStopWhilePosting_LeavesAboutToPostAndDoesNotThrow()
    {
        var run = BlockRun();
        var (runs, posted) = Store(run);
        var pullRequests = Substitute.For<IPullRequestClient>();
        using var stopping = new CancellationTokenSource();
        stopping.Cancel();
        pullRequests.PostCommentAsync(run.Repository, 50, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new OperationCanceledException(stopping.Token)));

        await Should.NotThrowAsync(
            () => Poster(runs, pullRequests).PostAsync(run.Id, run, stopping.Token));

        posted().ReviewComment.ShouldBe(ReviewComment.AboutToPost);
    }

    [Fact]
    public async Task PostAsync_ARunWithNoReviewBlock_PostsNothing()
    {
        var run = RunBuilder.Usual().OpeningPullRequest(50).Build();
        var (runs, posted) = Store(run);
        var pullRequests = Substitute.For<IPullRequestClient>();

        await Poster(runs, pullRequests).PostAsync(run.Id, run, CancellationToken.None);

        await pullRequests.DidNotReceiveWithAnyArgs()
            .PostCommentAsync(default!, default, default!, default);
        posted().ReviewComment.ShouldBeNull();
    }

    private static ReviewCommentPosting Poster(IRunStore runs, IPullRequestClient pullRequests)
    {
        var commits = Substitute.For<IStepCommits>();

        return new ReviewCommentPosting(
            runs,
            pullRequests,
            new ReviewCommentWords(commits),
            NullLogger<ReviewCommentPosting>.Instance);
    }

    private static (IRunStore Runs, Func<Run> Posted) Store(Run run)
    {
        var runs = Substitute.For<IRunStore>();
        var current = run;

        runs.Update(run.Id, Arg.Any<Func<Run, Run>>())
            .Returns(call =>
            {
                current = call.Arg<Func<Run, Run>>()(current);

                return current;
            });

        return (runs, () => current);
    }

    private static Run BlockRun() =>
        RunBuilder.InTheReviewBlock().OpeningPullRequest(50).Build();
}
