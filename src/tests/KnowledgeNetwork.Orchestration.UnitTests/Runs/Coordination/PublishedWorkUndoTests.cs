using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.Coordination;

/// <summary>Which GitHub refusals mean a pull request is gone rather than unread.</summary>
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
}
