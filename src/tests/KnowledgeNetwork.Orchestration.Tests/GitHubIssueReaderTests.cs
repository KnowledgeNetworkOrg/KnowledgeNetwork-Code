using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Reading an issue's text, and the facts beside it, for a person opening its card.
/// </summary>
/// <remarks>
/// Unlike a run's read, which carries on without the text, this one is said to the person, so a
/// failure travels as GitHub's own sentence instead of turning into "no such issue".
/// </remarks>
public sealed class GitHubIssueReaderTests
{
    [Fact]
    public async Task ReadCardAsync_Always_AsksForTheTextAndItsFacts()
    {
        // One call, and never the comments' words: the popup shows the text beside GitHub's own
        // facts, and an issue's comments can be long.
        var gh = new PretendGh(
            """
            {"body":"## What\nThe popup.","author":{"login":"cookc"},"createdAt":"2026-10-05T09:00:00Z",
             "comments":[{"author":{"login":"someone"},"createdAt":"2026-10-05T12:00:00Z","body":"earlier"},
                         {"author":{"login":"totorocupcake"},"createdAt":"2026-10-06T10:00:00Z","body":"later"}]}
            """);

        var card = await Reader(gh).ReadCardAsync("someone/some-repo", 262);

        Assert.Equal("## What\nThe popup.", card.Body);
        Assert.Equal("cookc", card.Author);
        Assert.Equal(DateTimeOffset.Parse("2026-10-05T09:00:00Z"), card.CreatedAt);
        Assert.Equal(2, card.CommentCount);
        Assert.Equal("totorocupcake", card.LatestCommentBy);
        Assert.Equal(DateTimeOffset.Parse("2026-10-06T10:00:00Z"), card.LatestCommentWhen);
        Assert.Equal(
            ["issue", "view", "262", "--repo", "someone/some-repo", "--json", "body,author,createdAt,comments"],
            gh.Args);
    }

    [Fact]
    public async Task ReadCardAsync_NoComments_LeavesTheLatestOut()
    {
        // Most cards have no comments: the count is 0, and there is no latest to name.
        var card = await Reader(new PretendGh(
                """{"body":"x","author":{"login":"cookc"},"createdAt":"2026-10-05T09:00:00Z","comments":[]}"""))
            .ReadCardAsync("someone/some-repo", 262);

        Assert.Equal(0, card.CommentCount);
        Assert.Null(card.LatestCommentBy);
        Assert.Null(card.LatestCommentWhen);
    }

    [Fact]
    public async Task ReadCardAsync_NullBody_ReturnsEmpty()
    {
        // An issue opened with no description has a null body, which is a card with no text, not
        // a failure to read one.
        var card = await Reader(new PretendGh(
                """{"body":null,"author":{"login":"cookc"},"createdAt":"2026-10-05T09:00:00Z"}"""))
            .ReadCardAsync("someone/some-repo", 262);

        Assert.Equal("", card.Body);
    }

    [Fact]
    public async Task ReadCardAsync_GhFails_Throws()
    {
        // Signed out or offline: the person needs gh's own sentence to know which, so the failure
        // is not swallowed into a null the way a run's read is.
        var reader = Reader(new FailingGh("gh: To get started with GitHub CLI, please run: gh auth login"));

        var thrown = await Assert.ThrowsAsync<GitHubCliException>(() => reader.ReadCardAsync("someone/some-repo", 262));

        Assert.Contains("gh auth login", thrown.Message);
    }

    [Theory]
    [InlineData("""{"title":"no body here"}""")]
    [InlineData("""{"body":42}""")]
    [InlineData("not json")]
    public async Task ReadCardAsync_UnreadableReply_Throws(string reply)
    {
        // A reply that is not an issue's text is said as a GitHub failure, never shown as the card's
        // text or thrown as something the endpoint does not catch.
        var reader = Reader(new PretendGh(reply));

        await Assert.ThrowsAsync<GitHubCliException>(() => reader.ReadCardAsync("someone/some-repo", 262));
    }

    private static GitHubIssueReader Reader(IGhCliRunner gh) =>
        new(gh, NullLogger<GitHubIssueReader>.Instance);

    private sealed class FailingGh(string message) : IGhCliRunner
    {
        public Task<string> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken = default) =>
            throw new GitHubCliException(message);
    }
}
