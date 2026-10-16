using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests.GitHub;

/// <summary>
/// Reading a GitHub project board, and asking for the right cards.
/// </summary>
/// <remarks>
/// The query is the only place the tool says what it wants from GitHub, so a filter that stops
/// being sent is a silent behaviour change. These tests hold the query to its word and check that a
/// column with no cards is still drawn.
/// </remarks>
public sealed class GitHubBoardClientTests
{
    [Fact]
    public async Task GetBoardAsync_Always_AsksForUnarchivedItemsOnly()
    {
        // Without this, nothing in the suite would notice the filter being removed, and archived
        // cards would quietly return to the board.
        var gh = new PretendGh(BoardResponse());

        await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        Assert.Contains(gh.Args, argument => argument.StartsWith("query=")
            && argument.Contains("items(first: 100, after: $after, archivedStates: [NOT_ARCHIVED])"));
    }

    [Fact]
    public async Task GetBoardAsync_Always_CarriesTheProjectAddress()
    {
        var gh = new PretendGh(BoardResponse());

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        Assert.Equal("https://github.com/users/someone/projects/1", board.Url);
        Assert.Equal("https://github.com/users/someone/projects/1/archive", board.ArchivedUrl);
    }

    [Fact]
    public async Task GetBoardAsync_ArchivedCardsExist_CountsGithubsTotal()
    {
        // 7 beside two cards: counting the cards would answer 2.
        var gh = new PretendGh(BoardResponse(archivedCount: 7));

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        Assert.Equal(7, board.ArchivedCount);
    }

    [Fact]
    public async Task GetBoardAsync_NoArchivedCards_CountsZero()
    {
        var gh = new PretendGh(BoardResponse(archivedCount: 0));

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        Assert.Equal(0, board.ArchivedCount);
    }

    [Fact]
    public async Task GetBoardAsync_Always_AsksForTheArchivedCount()
    {
        var gh = new PretendGh(BoardResponse());

        await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        Assert.Contains(gh.Args, argument => argument.StartsWith("query=")
            && argument.Contains("archived: items(first: 1, archivedStates: [ARCHIVED]) { totalCount }"));
    }

    [Fact]
    public async Task GetBoardAsync_ColumnWithNoCards_StaysDrawn()
    {
        // An empty column is information, not something to hide, so the board keeps every option
        // the project's Status field offers.
        var gh = new PretendGh(BoardResponse());

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        Assert.Equal(["Backlog", "Done"], board.Columns.Select(column => column.Name));
        Assert.Equal(["First", "Second"], board.Columns[0].Cards.Select(card => card.Title));
        Assert.Empty(board.Columns[1].Cards);
    }

    [Fact]
    public async Task GetBoardAsync_Always_AsksForTheContentType()
    {
        // Without it no card could ever be marked as a pull request.
        var gh = new PretendGh(BoardResponse());

        await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        Assert.Contains(gh.Args, argument => argument.StartsWith("query=")
            && argument.Contains("__typename"));
    }

    [Fact]
    public async Task GetBoardAsync_PullRequestCard_IsMarkedAsPullRequest()
    {
        // The board offers to close and reopen issues only, so it has to know which cards are not.
        var gh = new PretendGh(BoardResponse(types: ["Issue", "PullRequest"]));

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        Assert.False(board.Columns[0].Cards[0].IsPullRequest);
        Assert.True(board.Columns[0].Cards[1].IsPullRequest);
    }

    [Fact]
    public async Task GetBoardAsync_Always_AsksForLabelColours()
    {
        // Without it every label would fall back to a hue picked from its name.
        var gh = new PretendGh(BoardResponse());

        await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        Assert.Contains(gh.Args, argument => argument.StartsWith("query=")
            && argument.Contains("labels(first: 10) { nodes { name color } }"));
    }

    [Fact]
    public async Task GetBoardAsync_LabelHasColour_CarriesItOnTheCard()
    {
        var gh = new PretendGh(BoardResponse());

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        Assert.Equal([new BoardLabel("bug", "d73a4a")], board.Columns[0].Cards[0].Labels);
    }

    [Fact]
    public async Task GetBoardAsync_OptionNamedNoStatus_DrawsEachCardOnce()
    {
        // A real option of that name once shared its column with the unset cards, so its own cards
        // were drawn there and again in the option's column.
        var gh = new PretendGh(BoardResponse(options: ["no status", "Done"], statuses: [null, "no status"]));

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        Assert.Equal(["No Status (unset)", "no status", "Done"], board.Columns.Select(column => column.Name));
        Assert.Equal(["First"], board.Columns[0].Cards.Select(card => card.Title));
        Assert.Equal(["Second"], board.Columns[1].Cards.Select(card => card.Title));
        Assert.Equal(board.UnsetColumnName, board.Columns[0].Name);
    }

    /// <summary>
    /// One GitHub answer, under <c>data.user.projectV2</c>, carrying two cards and the archived
    /// count GitHub reports. A method rather than a constant so a test can pick the count, the
    /// Status options, and each card's Status, where null leaves it unset.
    /// </summary>
    private static string BoardResponse(
        int archivedCount = 7,
        IReadOnlyList<string>? types = null,
        IReadOnlyList<string>? options = null,
        IReadOnlyList<string?>? statuses = null)
    {
        var first = types is null ? "Issue" : types[0];
        var second = types is null ? "Issue" : types[1];
        var optionNodes = string.Join(
            ", ",
            (options ?? ["Backlog", "Done"]).Select((name, index) => $$"""{ "id": "option{{index}}", "name": "{{name}}" }"""));

        string StatusNodes(int card) => (statuses ?? ["Backlog", "Backlog"])[card] is { } status
            ? $$"""{ "name": "{{status}}", "field": { "name": "Status" } }"""
            : "";

        return $$"""
        {
          "data": {
            "user": {
              "projectV2": {
                "id": "PVT_board",
                "title": "A project",
                "url": "https://github.com/users/someone/projects/1",
                "field": {
                  "id": "PVTSSF_status",
                  "name": "Status",
                  "options": [{{optionNodes}}]
                },
                "archived": { "totalCount": {{archivedCount}} },
                "items": {
                  "pageInfo": { "hasNextPage": false },
                  "nodes": [
                    {
                      "id": "PVTI_card1",
                      "fieldValues": { "nodes": [{{StatusNodes(0)}}] },
                      "content": {
                        "__typename": "{{first}}",
                        "number": 1,
                        "title": "First",
                        "state": "OPEN",
                        "url": "https://github.com/owner/repo/issues/1",
                        "repository": { "nameWithOwner": "owner/repo" },
                        "labels": { "nodes": [{ "name": "bug", "color": "d73a4a" }] },
                        "assignees": { "nodes": [{ "login": "someone" }] }
                      }
                    },
                    {
                      "id": "PVTI_card2",
                      "fieldValues": { "nodes": [{{StatusNodes(1)}}] },
                      "content": {
                        "__typename": "{{second}}",
                        "number": 2,
                        "title": "Second",
                        "state": "CLOSED",
                        "url": "https://github.com/owner/repo/issues/2",
                        "repository": { "nameWithOwner": "owner/repo" },
                        "labels": { "nodes": [] },
                        "assignees": { "nodes": [] }
                      }
                    }
                  ]
                }
              }
            }
          }
        }
        """;
    }
}
