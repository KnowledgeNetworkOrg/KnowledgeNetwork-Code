using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests.Agents;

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
    public async Task ReadCardAsync_Always_AsksForTheTextAndTheNewestComments()
    {
        // GraphQL, with comments(last: 100), because the popup draws the thread and `first` would
        // bring back a long thread's OLDEST comments as if they were the latest.
        var gh = new PretendGh(
            """
            {"data":{"repository":{"issueOrPullRequest":{
              "body":"## What\nThe popup.",
              "author":{"login":"cookc"},
              "createdAt":"2026-10-05T09:00:00Z",
              "comments":{"totalCount":2,"nodes":[
                {"id":"c1","author":{"login":"someone"},"createdAt":"2026-10-05T12:00:00Z","body":"earlier"},
                {"id":"c2","author":{"login":"totorocupcake"},"createdAt":"2026-10-06T10:00:00Z","body":"later"}
              ]}
            }}}}
            """);

        var card = await Reader(gh).ReadCardAsync("someone/some-repo", 262);

        Assert.Equal("## What\nThe popup.", card.Body);
        Assert.Equal("cookc", card.Author);
        Assert.Equal(DateTimeOffset.Parse("2026-10-05T09:00:00Z"), card.CreatedAt);
        Assert.Equal(2, card.CommentCount);
        Assert.Equal(2, card.Comments.Count);
        Assert.Equal("c1", card.Comments[0].Id);
        Assert.Equal("someone", card.Comments[0].By);
        Assert.Equal(DateTimeOffset.Parse("2026-10-05T12:00:00Z"), card.Comments[0].At);
        Assert.Equal("earlier", card.Comments[0].Body);
        Assert.Equal("c2", card.Comments[1].Id);

        Assert.Equal(10, gh.Args.Count);
        Assert.Equal(new[] { "api", "graphql" }, gh.Args.Take(2));
        Assert.Equal(new[] { "-f", "owner=someone" }, gh.Args.Skip(2).Take(2));
        Assert.Equal(new[] { "-f", "name=some-repo" }, gh.Args.Skip(4).Take(2));
        Assert.Equal(new[] { "-F", "number=262" }, gh.Args.Skip(6).Take(2));
        Assert.Equal("-f", gh.Args[8]);
        Assert.StartsWith("query=query($owner", gh.Args[9]);
        Assert.Contains("issueOrPullRequest", gh.Args[9]);
        Assert.Contains("comments(last: 100)", gh.Args[9]);

        // The fake answers any query alike, so only the query itself shows a pull request is asked for.
        Assert.Contains("... on Issue", gh.Args[9]);
        Assert.Contains("... on PullRequest", gh.Args[9]);
    }

    [Fact]
    public async Task ReadCardAsync_PullRequestCard_ReadsItsTextAndComments()
    {
        // A board card can be a pull request, and it opens in the same popup. GitHub has no Issue
        // for a pull request's number, so the reader must ask for either kind and read both alike.
        var gh = new PretendGh(
            """
            {"data":{"repository":{"issueOrPullRequest":{
              "body":"## The change",
              "author":{"login":"cookc"},
              "createdAt":"2026-10-05T09:00:00Z",
              "comments":{"totalCount":1,"nodes":[
                {"id":"c1","author":{"login":"someone"},"createdAt":"2026-10-06T10:00:00Z","body":"a note"}
              ]}
            }}}}
            """);

        var card = await Reader(gh).ReadCardAsync("someone/some-repo", 262);

        Assert.Equal("## The change", card.Body);
        Assert.Equal("cookc", card.Author);
        Assert.Equal(1, card.CommentCount);
        Assert.Equal("a note", Assert.Single(card.Comments).Body);
    }

    [Fact]
    public async Task ReadCardAsync_NoComments_ReadsNone()
    {
        // Most cards have no comments: the count is 0 and the thread is empty.
        var card = await Reader(new PretendGh(
                """{"data":{"repository":{"issueOrPullRequest":{"body":"x","author":{"login":"cookc"},"createdAt":"2026-10-05T09:00:00Z","comments":{"totalCount":0,"nodes":[]}}}}}"""))
            .ReadCardAsync("someone/some-repo", 262);

        Assert.Equal(0, card.CommentCount);
        Assert.Empty(card.Comments);
    }

    [Fact]
    public async Task ReadCardAsync_NullBody_ReturnsEmpty()
    {
        // An issue opened with no description has a null body, which is a card with no text, not
        // a failure to read one.
        var card = await Reader(new PretendGh(
                """{"data":{"repository":{"issueOrPullRequest":{"body":null,"author":{"login":"cookc"},"createdAt":"2026-10-05T09:00:00Z"}}}}"""))
            .ReadCardAsync("someone/some-repo", 262);

        Assert.Equal("", card.Body);
    }

    [Fact]
    public async Task ReadCardAsync_DeletedAuthor_ReadsNoLogin()
    {
        // A deleted account comes back as a null author; the popup draws it as "ghost", so the
        // login travels as null and never as a made-up name.
        var card = await Reader(new PretendGh(
                """{"data":{"repository":{"issueOrPullRequest":{"body":"x","author":{"login":"cookc"},"createdAt":"2026-10-05T09:00:00Z","comments":{"totalCount":1,"nodes":[{"id":"c1","author":null,"createdAt":"2026-10-06T10:00:00Z","body":"gone"}]}}}}}"""))
            .ReadCardAsync("someone/some-repo", 262);

        var comment = Assert.Single(card.Comments);
        Assert.Null(comment.By);
    }

    [Fact]
    public async Task ReadCardAsync_GhFails_Throws()
    {
        // Signed out or offline: the person needs gh's own sentence to know which, so the failure
        // is not swallowed into a null the way a run's read is.
        var reader = Reader(new RefusingGh("gh: To get started with GitHub CLI, please run: gh auth login"));

        var thrown = await Assert.ThrowsAsync<GitHubCliException>(() => reader.ReadCardAsync("someone/some-repo", 262));

        Assert.Contains("gh auth login", thrown.Message);
    }

    [Theory]
    [InlineData("""{"title":"no body here"}""")]
    [InlineData("""{"data":{"repository":{"issueOrPullRequest":null}}}""")]
    [InlineData("""{"data":{"repository":{"issueOrPullRequest":{"body":42,"createdAt":"2026-10-05T09:00:00Z"}}}}""")]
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
}
