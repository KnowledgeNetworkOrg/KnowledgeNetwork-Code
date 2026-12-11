using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

/// <summary>
/// Reading an issue's text, and the facts beside it, for a person opening its card and for a run's
/// brief.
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

        card.Body.ShouldBe("## What\nThe popup.");
        card.Author.ShouldBe("cookc");
        card.CreatedAt.ShouldBe(DateTimeOffset.Parse("2026-10-05T09:00:00Z"));
        card.CommentCount.ShouldBe(2);
        card.Comments.Count.ShouldBe(2);
        card.Comments[0].Id.ShouldBe("c1");
        card.Comments[0].By.ShouldBe("someone");
        card.Comments[0].At.ShouldBe(DateTimeOffset.Parse("2026-10-05T12:00:00Z"));
        card.Comments[0].Body.ShouldBe("earlier");
        card.Comments[1].Id.ShouldBe("c2");

        gh.Args.Count.ShouldBe(10);
        gh.Args.Take(2).ShouldBe(new[] { "api", "graphql" });
        gh.Args.Skip(2).Take(2).ShouldBe(new[] { "-f", "owner=someone" });
        gh.Args.Skip(4).Take(2).ShouldBe(new[] { "-f", "name=some-repo" });
        gh.Args.Skip(6).Take(2).ShouldBe(new[] { "-F", "number=262" });
        gh.Args[8].ShouldBe("-f");
        gh.Args[9].ShouldStartWith("query=query($owner", Case.Sensitive);
        gh.Args[9].ShouldContain("issueOrPullRequest", Case.Sensitive);
        gh.Args[9].ShouldContain("comments(last: 100)", Case.Sensitive);

        // The fake answers any query alike, so only the query itself shows a pull request is asked for.
        gh.Args[9].ShouldContain("... on Issue", Case.Sensitive);
        gh.Args[9].ShouldContain("... on PullRequest", Case.Sensitive);
    }

    [Fact]
    public async Task ReadCardAsync_Always_AsksForTitleStateLinkAndLabelNames()
    {
        var gh = new PretendGh(
            """{"data":{"repository":{"issueOrPullRequest":{"body":"x","createdAt":"2026-10-05T09:00:00Z"}}}}""");

        await Reader(gh).ReadCardAsync("someone/some-repo", 262);

        gh.Args[9].ShouldContain("title", Case.Sensitive);
        gh.Args[9].ShouldContain("state", Case.Sensitive);
        gh.Args[9].ShouldContain("url", Case.Sensitive);
        gh.Args[9].ShouldContain("labels(first: 20)", Case.Sensitive);
        gh.Args[9].ShouldContain("... on Issue", Case.Sensitive);
        gh.Args[9].ShouldContain("... on PullRequest", Case.Sensitive);
    }

    [Fact]
    public async Task ReadCardAsync_CardWithTitleStateLinkAndLabels_ReadsThem()
    {
        var gh = new PretendGh(
            """
            {"data":{"repository":{"issueOrPullRequest":{
              "body":"x",
              "author":{"login":"cookc"},
              "createdAt":"2026-10-05T09:00:00Z",
              "title":"The agent steps",
              "state":"MERGED",
              "url":"https://github.com/someone/some-repo/pull/262",
              "labels":{"nodes":[{"name":"bug"},{"name":"help wanted"},{}]}
            }}}}
            """);

        var card = await Reader(gh).ReadCardAsync("someone/some-repo", 262);

        card.Title.ShouldBe("The agent steps");
        card.State.ShouldBe("MERGED");
        card.Url.ShouldBe("https://github.com/someone/some-repo/pull/262");
        card.Labels.ShouldBe(["bug", "help wanted"]);
    }

    [Fact]
    public async Task ReadCardAsync_CardWithoutTitleStateLinkOrLabels_ReadsThemEmpty()
    {
        // The reader's existing answers carry none of these, so any missing member must read as
        // empty rather than throw.
        var card = await Reader(new PretendGh(
                """{"data":{"repository":{"issueOrPullRequest":{"body":"x","author":{"login":"cookc"},"createdAt":"2026-10-05T09:00:00Z"}}}}"""))
            .ReadCardAsync("someone/some-repo", 262);

        card.Title.ShouldBe("");
        card.State.ShouldBe("");
        card.Url.ShouldBe("");
        card.Labels.ShouldBeEmpty();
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

        card.Body.ShouldBe("## The change");
        card.Author.ShouldBe("cookc");
        card.CommentCount.ShouldBe(1);
        card.Comments.ShouldHaveSingleItem().Body.ShouldBe("a note");
    }

    [Fact]
    public async Task ReadCardAsync_NoComments_ReadsNone()
    {
        // Most cards have no comments: the count is 0 and the thread is empty.
        var card = await Reader(new PretendGh(
                """{"data":{"repository":{"issueOrPullRequest":{"body":"x","author":{"login":"cookc"},"createdAt":"2026-10-05T09:00:00Z","comments":{"totalCount":0,"nodes":[]}}}}}"""))
            .ReadCardAsync("someone/some-repo", 262);

        card.CommentCount.ShouldBe(0);
        card.Comments.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReadCardAsync_NullBody_ReturnsEmpty()
    {
        // An issue opened with no description has a null body, which is a card with no text, not
        // a failure to read one.
        var card = await Reader(new PretendGh(
                """{"data":{"repository":{"issueOrPullRequest":{"body":null,"author":{"login":"cookc"},"createdAt":"2026-10-05T09:00:00Z"}}}}"""))
            .ReadCardAsync("someone/some-repo", 262);

        card.Body.ShouldBe("");
    }

    [Fact]
    public async Task ReadCardAsync_DeletedAuthor_ReadsNoLogin()
    {
        // A deleted account comes back as a null author; the popup draws it as "ghost", so the
        // login travels as null and never as a made-up name.
        var card = await Reader(new PretendGh(
                """{"data":{"repository":{"issueOrPullRequest":{"body":"x","author":{"login":"cookc"},"createdAt":"2026-10-05T09:00:00Z","comments":{"totalCount":1,"nodes":[{"id":"c1","author":null,"createdAt":"2026-10-06T10:00:00Z","body":"gone"}]}}}}}"""))
            .ReadCardAsync("someone/some-repo", 262);

        var comment = card.Comments.ShouldHaveSingleItem();
        comment.By.ShouldBeNull();
    }

    [Fact]
    public async Task ReadCardAsync_GhFails_Throws()
    {
        // Signed out or offline: the person needs gh's own sentence to know which, so the failure
        // is not swallowed into a null the way a run's read is.
        var reader = Reader(new RefusingGh("gh: To get started with GitHub CLI, please run: gh auth login"));

        var thrown = await Should.ThrowAsync<GitHubCliException>(() => reader.ReadCardAsync("someone/some-repo", 262));

        thrown.ShouldBeOfType<GitHubCliException>().Message.ShouldContain("gh auth login", Case.Sensitive);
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

        var thrown = await Should.ThrowAsync<GitHubCliException>(() => reader.ReadCardAsync("someone/some-repo", 262));

        thrown.ShouldBeOfType<GitHubCliException>();
    }

    [Fact]
    public async Task ReadAsync_CommentsFromEachAssociation_ReadsAllWithWhetherEachWriterIsTrusted()
    {
        // The agent may only act on a comment from someone on the repository, so the read carries
        // GitHub's standing for each writer rather than a login to judge later.
        var gh = new PretendGh(
            """
            {"data":{"repository":{"issueOrPullRequest":{
              "number":31,
              "title":"The agent steps",
              "body":"Make it real.",
              "url":"https://github.com/someone/some-repo/issues/31",
              "author":{"login":"writer"},
              "authorAssociation":"OWNER",
              "comments":{"nodes":[
                {"author":{"login":"owner"},"authorAssociation":"OWNER","createdAt":"2026-09-07T10:00:00Z","body":"from the owner"},
                {"author":{"login":"helper"},"authorAssociation":"COLLABORATOR","createdAt":"2026-09-07T11:00:00Z","body":"from a collaborator"},
                {"author":{"login":"stranger"},"authorAssociation":"NONE","createdAt":"2026-09-07T12:00:00Z","body":"from outside"}
              ]}
            }}}}
            """);

        var issue = await Reader(gh).ReadAsync("someone/some-repo", 31);

        issue.ShouldNotBeNull();
        issue.Number.ShouldBe(31);
        issue.Title.ShouldBe("The agent steps");
        issue.Body.ShouldBe("Make it real.");
        issue.Url.ShouldBe("https://github.com/someone/some-repo/issues/31");
        issue.WrittenByTrustedWriter.ShouldBeTrue();

        issue.Comments.Select(comment => (comment.Author, comment.IsTrusted))
            .ShouldBe([("owner", true), ("helper", true), ("stranger", false)]);

        gh.Args.Take(2).ShouldBe(new[] { "api", "graphql" });
        gh.Args[9].ShouldContain("issueOrPullRequest", Case.Sensitive);
        gh.Args[9].ShouldContain("authorAssociation", Case.Sensitive);
        gh.Args[9].ShouldContain("comments(last: 100)", Case.Sensitive);
    }

    [Theory]
    [InlineData("OWNER", true)]
    [InlineData("MEMBER", true)]
    [InlineData("COLLABORATOR", true)]
    [InlineData("CONTRIBUTOR", false)]
    [InlineData("FIRST_TIME_CONTRIBUTOR", false)]
    [InlineData("FIRST_TIMER", false)]
    [InlineData("NONE", false)]
    public async Task ReadAsync_CardWriter_IsTrustedOnlyForGitHubsRepositoryStanding(
        string association, bool trusted)
    {
        // A card's own writer matters as much as a commenter's: an outside writer can edit the card
        // after the owner put it on the board.
        var gh = new PretendGh(
            """
            {"data":{"repository":{"issueOrPullRequest":{
              "number":31,
              "title":"The agent steps",
              "body":"Make it real.",
              "url":"https://github.com/someone/some-repo/issues/31",
              "author":{"login":"writer"},
              "authorAssociation":"ASSOCIATION",
              "comments":{"nodes":[]}
            }}}}
            """.Replace("ASSOCIATION", association));

        var issue = await Reader(gh).ReadAsync("someone/some-repo", 31);

        issue.ShouldNotBeNull();
        issue.WrittenByTrustedWriter.ShouldBe(trusted);
    }

    [Fact]
    public async Task ReadAsync_GhFails_ReturnsNull()
    {
        var reader = Reader(new RefusingGh("gh: To get started with GitHub CLI, please run: gh auth login"));

        (await reader.ReadAsync("someone/some-repo", 31)).ShouldBeNull();
    }

    [Fact]
    public async Task ReadAsync_DeletedAccounts_AreOutsideWritersWhateverTheirStanding()
    {
        // GitHub leaves no author for a deleted account, so nothing says who wrote its words.
        var gh = new PretendGh(
            """
            {"data":{"repository":{"issueOrPullRequest":{
              "number":31,
              "title":"The agent steps",
              "body":"Make it real.",
              "url":"https://github.com/someone/some-repo/issues/31",
              "author":null,
              "authorAssociation":"MEMBER",
              "comments":{"nodes":[
                {"author":null,"authorAssociation":"MEMBER","createdAt":"2026-09-07T10:00:00Z","body":"from a deleted account"}
              ]}
            }}}}
            """);

        var issue = await Reader(gh).ReadAsync("someone/some-repo", 31);

        issue.ShouldNotBeNull();
        issue.WrittenByTrustedWriter.ShouldBeFalse();
        issue.Comments.Select(comment => (comment.Author, comment.IsTrusted)).ShouldBe([("someone", false)]);
    }

    [Fact]
    public async Task ReadAsync_OutsideWriter_CarriesTheLogin()
    {
        var gh = new PretendGh(
            """
            {"data":{"repository":{"issueOrPullRequest":{
              "number":31,
              "title":"The agent steps",
              "body":"Make it real.",
              "url":"https://github.com/someone/some-repo/issues/31",
              "author":{"login":"stranger"},
              "authorAssociation":"NONE",
              "comments":{"nodes":[]}
            }}}}
            """);

        var issue = await Reader(gh).ReadAsync("someone/some-repo", 31);

        issue.ShouldNotBeNull();
        issue.Writer.ShouldBe("stranger");
        issue.WrittenByTrustedWriter.ShouldBeFalse();
    }

    [Fact]
    public async Task ReadAsync_DeletedAuthor_CarriesAnEmptyWriter()
    {
        var gh = new PretendGh(
            """
            {"data":{"repository":{"issueOrPullRequest":{
              "number":31,
              "title":"The agent steps",
              "body":"Make it real.",
              "url":"https://github.com/someone/some-repo/issues/31",
              "author":null,
              "authorAssociation":"OWNER",
              "comments":{"nodes":[]}
            }}}}
            """);

        var issue = await Reader(gh).ReadAsync("someone/some-repo", 31);

        issue.ShouldNotBeNull();
        issue.Writer.ShouldBe("");
        issue.WrittenByTrustedWriter.ShouldBeFalse();
    }

    [Fact]
    public async Task ReadAsync_OutsideWritersCardWithEarlierPages_ReadsNoFurther()
    {
        // The run stops on the card's writer alone, and an older page that failed to read would
        // otherwise leave the run on the card's title, which runs as trusted.
        var gh = new ReplyingGh(
            """
            {"data":{"repository":{"issueOrPullRequest":{
              "number":31,
              "title":"The agent steps",
              "body":"Make it real.",
              "url":"https://github.com/someone/some-repo/issues/31",
              "author":{"login":"stranger"},
              "authorAssociation":"NONE",
              "comments":{
                "pageInfo":{"hasPreviousPage":true,"startCursor":"c2"},
                "nodes":[]
              }
            }}}}
            """);

        var issue = await Reader(gh).ReadAsync("someone/some-repo", 31);

        issue.ShouldNotBeNull();
        issue.WrittenByTrustedWriter.ShouldBeFalse();
        gh.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task ReadAsync_EarlierPage_HasItsTrustedCommentsKeptInOrder()
    {
        // A hundred outside comments must not hide the trusted ones before them: the read walks
        // back through the thread until GitHub says there is no older page.
        var gh = new ReplyingGh(
            """
            {"data":{"repository":{"issueOrPullRequest":{
              "number":31,
              "title":"The agent steps",
              "body":"Make it real.",
              "url":"https://github.com/someone/some-repo/issues/31",
              "author":{"login":"writer"},
              "authorAssociation":"OWNER",
              "comments":{
                "pageInfo":{"hasPreviousPage":true,"startCursor":"c2"},
                "nodes":[
                  {"author":{"login":"stranger"},"authorAssociation":"NONE","createdAt":"2026-09-07T12:00:00Z","body":"newest outside"}
                ]
              }
            }}}}
            """,
            """
            {"data":{"repository":{"issueOrPullRequest":{
              "comments":{
                "pageInfo":{"hasPreviousPage":false,"startCursor":"c0"},
                "nodes":[
                  {"author":{"login":"owner"},"authorAssociation":"OWNER","createdAt":"2026-09-07T09:00:00Z","body":"oldest trusted"}
                ]
              }
            }}}}
            """);

        var issue = await Reader(gh).ReadAsync("someone/some-repo", 31);

        issue.ShouldNotBeNull();
        issue.Comments.Select(comment => (comment.Author, comment.IsTrusted))
            .ShouldBe([("owner", true), ("stranger", false)]);

        gh.Calls.ShouldBe(2);
        gh.Args.ShouldContain("before=c2");
    }

    private static GitHubIssueReader Reader(IGhCliRunner gh) =>
        new(gh, NullLogger<GitHubIssueReader>.Instance);

    /// <summary>Answers each call with the next reply, the last one again after they run out.</summary>
    private sealed class ReplyingGh(params string[] replies) : IGhCliRunner
    {
        public int Calls { get; private set; }

        public IReadOnlyList<string> Args { get; private set; } = [];

        public Task<string> RunAsync(
            IReadOnlyList<string> args, CancellationToken cancellationToken = default)
        {
            Args = args;

            return Task.FromResult(replies[Math.Min(Calls++, replies.Length - 1)]);
        }
    }
}
