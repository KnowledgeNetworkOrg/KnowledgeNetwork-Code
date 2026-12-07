using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.TestSupport.Builders;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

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
    public async Task PostAsync_ACommentInThreeParts_PostsThemInOrderAndKeepsTheFirstAddress()
    {
        var run = RunWithMoreFindingsThanOneCommentTakes();
        var (runs, posted) = Store(run);
        var pullRequests = Substitute.For<IPullRequestClient>();
        var posts = 0;
        pullRequests.PostCommentAsync(run.Repository, 50, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => $"https://github.com/someone/some-repo/pull/50#issuecomment-{++posts}");

        await Poster(runs, pullRequests).PostAsync(run.Id, run, CancellationToken.None);

        var sent = SentTexts(pullRequests);

        sent.Count.ShouldBeGreaterThanOrEqualTo(3);

        // Each part names its place and the count, so a part missing or out of order shows here.
        for (var index = 0; index < sent.Count; index++)
        {
            sent[index].ShouldStartWith($"part {index + 1} of {sent.Count}", Case.Sensitive);
        }

        posted().ReviewComment.ShouldNotBeNull();
        posted().ReviewComment!.State.ShouldBe(ReviewCommentState.Posted);
        posted().ReviewComment!.Url.ShouldBe("https://github.com/someone/some-repo/pull/50#issuecomment-1");
    }

    [Fact]
    public async Task PostAsync_ThePostFailsAfterTheFirstPart_RecordsFailedWithNoAddress()
    {
        var run = RunWithMoreFindingsThanOneCommentTakes();
        var (runs, posted) = Store(run);
        var pullRequests = Substitute.For<IPullRequestClient>();
        pullRequests.PostCommentAsync(run.Repository, 50, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult("https://github.com/someone/some-repo/pull/50#issuecomment-1"),
                Task.FromException<string>(new GitHubCliException("GitHub said no.")));

        var parts = await new ReviewCommentWords(Substitute.For<IStepCommits>()).PartsAsync(run);

        // Without a third part the stop after the second would prove nothing.
        parts.Count.ShouldBeGreaterThanOrEqualTo(3);

        await Should.NotThrowAsync(
            () => Poster(runs, pullRequests).PostAsync(run.Id, run, CancellationToken.None));

        SentTexts(pullRequests).Count.ShouldBe(2);
        posted().ReviewComment.ShouldNotBeNull();
        posted().ReviewComment!.State.ShouldBe(ReviewCommentState.Failed);
        posted().ReviewComment!.Url.ShouldBeNull();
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

    /// <summary>The texts the client was asked to post, in the order it was asked.</summary>
    private static List<string> SentTexts(IPullRequestClient pullRequests) =>
        pullRequests.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IPullRequestClient.PostCommentAsync))
            .Select(call => (string)call.GetArguments()[2]!)
            .ToList();

    /// <summary>
    /// A run whose findings alone pass what one comment takes, so its comment goes in parts;
    /// <see cref="ReviewCommentWords"/> is sealed, so the parts are made by giving it this much.
    /// </summary>
    private static Run RunWithMoreFindingsThanOneCommentTakes()
    {
        var reports = Enumerable.Range(1, 400)
            .Select(index => new FindingReport
            {
                Bucket = FindingBucket.MustFix,
                What = string.Join(' ', Enumerable.Repeat("This finding is long enough to fill a row", 6))
                    + $" It is finding {index}.",
                File = "src/Code.cs",
                Line = index,
            })
            .ToList();

        var run = RunBuilder.InTheReviewBlock()
            .AtLevel(ReviewLevels.LenientName)
            .OpeningPullRequest(50)
            .Build();

        return run with
        {
            Steps = run.Steps
                .Select(step => step.Kind == RunStepKind.Review
                    ? step with
                    {
                        State = RunStepState.Succeeded,
                        Round = 1,
                        Commit = "reviewcommit",
                        ReviewVerdict = ReviewVerdict.Revise,
                        Findings = new StepFindings { Reports = reports },
                    }
                    : step)
                .ToList(),
        };
    }
}
