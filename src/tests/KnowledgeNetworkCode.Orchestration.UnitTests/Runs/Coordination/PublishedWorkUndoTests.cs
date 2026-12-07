using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.TestSupport.Builders;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

/// <summary>Which GitHub refusals mean a pull request is gone rather than unread, and what the undo found.</summary>
public sealed class PublishedWorkUndoTests
{
    [Theory]
    [InlineData(
        "GraphQL: Could not resolve to a PullRequest with the number of 50. (repository.pullRequest)",
        true)]
    [InlineData(
        "GraphQL: Could not resolve to a Repository with the name 'someone/some-repo'. (repository)",
        true)]
    [InlineData(
        "graphql: could not resolve to a pullrequest with the number of 50. (repository.pullRequest)",
        true)]
    [InlineData("error connecting to api.github.com: Could not resolve host: api.github.com", false)]
    [InlineData("The GitHub CLI exited with code 1.", false)]
    public void PullRequestGone_GitHubMessage_TrueOnlyWhenItSaysThePullRequestIsNotThere(string message, bool expected) =>
        PublishedWorkUndo.PullRequestGone(new GitHubCliException(message)).ShouldBe(expected);

    [Theory]
    [InlineData("open", "Closed")]
    [InlineData("closed", "Closed")]
    [InlineData("merged", "Merged")]
    [InlineData("gone", "Gone")]
    [InlineData("none", "None")]
    public async Task UndoPublishedAsync_WhatBecameOfThePullRequest_SaysWhich(string fate, string expected)
    {
        var runs = Substitute.For<IRunStore>();
        runs.All().Returns([]);

        var pullRequests = Substitute.For<IPullRequestClient>();
        pullRequests.StateAsync("someone/some-repo", 50, Arg.Any<CancellationToken>())
            .Returns(_ => fate switch
            {
                "open" => PullRequestState.Open,
                "closed" => PullRequestState.Closed,
                "merged" => PullRequestState.Merged,
                _ => throw new GitHubCliException(
                    "GraphQL: Could not resolve to a PullRequest with the number of 50. (repository.pullRequest)"),
            });

        var run = fate == "none"
            ? RunBuilder.Usual().Build()
            : RunBuilder.Usual().OpeningPullRequest(50).Build();

        var undo = await Undo(runs, pullRequests).UndoPublishedAsync(run, CancellationToken.None);

        undo.DealtWith.ShouldBeTrue();
        undo.PullRequest.ShouldBe(Enum.Parse<UndoPullRequest>(expected));
    }

    private static PublishedWorkUndo Undo(IRunStore runs, IPullRequestClient pullRequests) =>
        new(
            runs,
            pullRequests,
            Substitute.For<IBranchClient>(),
            Substitute.For<IBoardStatusWriter>(),
            NullLogger<PublishedWorkUndo>.Instance);
}
