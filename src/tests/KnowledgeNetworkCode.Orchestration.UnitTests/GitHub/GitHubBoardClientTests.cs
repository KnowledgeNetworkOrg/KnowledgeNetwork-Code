using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.GitHub;

/// <summary>
/// Reading a GitHub project board, and asking for the right cards.
/// </summary>
/// <remarks>
/// The query is the only place the tool says what it wants from GitHub, so a filter that stops
/// being sent is a silent behaviour change. These tests hold the query to its word and check that a
/// column with no cards is still drawn.
/// </remarks>
public sealed partial class GitHubBoardClientTests
{
    [Fact]
    public async Task GetBoardAsync_Always_AsksForUnarchivedItemsOnly()
    {
        // Without this, nothing in the suite would notice the filter being removed, and archived
        // cards would quietly return to the board.
        var gh = new PretendGh(BoardResponse());

        await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        gh.Args.ShouldContain(argument => argument.StartsWith("query=")
            && argument.Contains("items(first: 100, after: $after, archivedStates: [NOT_ARCHIVED])"));
    }

    [Fact]
    public async Task GetBoardAsync_Always_CarriesTheProjectAddress()
    {
        var gh = new PretendGh(BoardResponse());

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        board.Url.ShouldBe("https://github.com/users/someone/projects/1");
        board.ArchivedUrl.ShouldBe("https://github.com/users/someone/projects/1/archive");
    }

    [Fact]
    public async Task GetBoardAsync_Always_CarriesTheBoardsOwnerAndNumberOnEachCard()
    {
        // The Run panel names the card's board so a start finds its project's profile without asking.
        var gh = new PretendGh(BoardResponse());

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        board.Columns[0].Cards.ShouldAllBe(card => card.BoardOwner == "someone" && card.BoardNumber == 1);
    }

    [Fact]
    public async Task GetBoardAsync_ArchivedCardsExist_CountsGithubsTotal()
    {
        // 7 beside two cards: counting the cards would answer 2.
        var gh = new PretendGh(BoardResponse(archivedCount: 7));

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        board.ArchivedCount.ShouldBe(7);
    }

    [Fact]
    public async Task GetBoardAsync_NoArchivedCards_CountsZero()
    {
        var gh = new PretendGh(BoardResponse(archivedCount: 0));

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        board.ArchivedCount.ShouldBe(0);
    }

    [Fact]
    public async Task GetBoardAsync_Always_AsksForTheArchivedCount()
    {
        var gh = new PretendGh(BoardResponse());

        await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        gh.Args.ShouldContain(argument => argument.StartsWith("query=")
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

        board.Columns.Select(column => column.Name).ShouldBe(["Backlog", "Done"]);
        board.Columns[0].Cards.Select(card => card.Title).ShouldBe(["First", "Second"]);
        board.Columns[1].Cards.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetBoardAsync_Always_AsksForTheContentType()
    {
        // Without it no card could ever be marked as a pull request.
        var gh = new PretendGh(BoardResponse());

        await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        gh.Args.ShouldContain(argument => argument.StartsWith("query=")
            && argument.Contains("__typename"));
    }

    [Fact]
    public async Task GetBoardAsync_PullRequestCard_IsMarkedAsPullRequest()
    {
        // The board offers to close and reopen issues only, so it has to know which cards are not.
        var gh = new PretendGh(BoardResponse(types: ["Issue", "PullRequest"]));

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        board.Columns[0].Cards[0].IsPullRequest.ShouldBeFalse();
        board.Columns[0].Cards[1].IsPullRequest.ShouldBeTrue();
    }

    [Fact]
    public async Task GetBoardAsync_Always_AsksForLabelColours()
    {
        // Without it every label would fall back to a hue picked from its name.
        var gh = new PretendGh(BoardResponse());

        await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        gh.Args.ShouldContain(argument => argument.StartsWith("query=")
            && argument.Contains("labels(first: 10) { nodes { name color } }"));
    }

    [Fact]
    public async Task GetBoardAsync_LabelHasColour_CarriesItOnTheCard()
    {
        var gh = new PretendGh(BoardResponse());

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        board.Columns[0].Cards[0].Labels.ShouldBe([new BoardLabel("bug", "d73a4a")]);
    }

    [Fact]
    public async Task GetBoardAsync_OptionNamedNoStatus_DrawsEachCardOnce()
    {
        // A real option of that name once shared its column with the unset cards, so its own cards
        // were drawn there and again in the option's column.
        var gh = new PretendGh(BoardResponse(options: ["no status", "Done"], statuses: [null, "no status"]));

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        board.Columns.Select(column => column.Name).ShouldBe(["No Status (unset)", "no status", "Done"]);
        board.Columns[0].Cards.Select(card => card.Title).ShouldBe(["First"]);
        board.Columns[1].Cards.Select(card => card.Title).ShouldBe(["Second"]);
        board.Columns[0].Name.ShouldBe(board.UnsetColumnName);
    }

    [Fact]
    public async Task GetBoardAsync_Always_TakesFetchedAtFromItsClock()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var gh = new PretendGh(BoardResponse());

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance, time)
            .GetBoardAsync("someone", 1);

        board.FetchedAt.ShouldBe(time.GetUtcNow());
    }

    [Fact]
    public async Task GetBoardAsync_Always_AsksForTheCreationAndUpdateTimes()
    {
        // The board sorts a column by these as a local view, so a card without them would sort last.
        var gh = new PretendGh(BoardResponse());

        await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        gh.Args.ShouldContain(argument => argument.StartsWith("query=")
            && argument.Contains("createdAt updatedAt"));
    }

    [Fact]
    public async Task GetBoardAsync_CardTimes_ReachTheCardUnchanged()
    {
        // Byte for byte: the frontend reads them as ISO moments, so a re-worded or parsed value
        // would be a change the board did not ask for.
        var gh = new PretendGh(BoardResponse());

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        board.Columns[0].Cards[0].CreatedAt.ShouldBe("2026-01-02T03:04:05Z");
        board.Columns[0].Cards[0].UpdatedAt.ShouldBe("2026-02-03T04:05:06Z");
        board.Columns[0].Cards[1].CreatedAt.ShouldBe("2025-11-12T13:14:15Z");
        board.Columns[0].Cards[1].UpdatedAt.ShouldBe("2025-12-13T14:15:16Z");
    }

    [Fact]
    public async Task GetBoardAsync_Always_AsksForTheClosingTime()
    {
        // The Done column groups by when GitHub closed the issue, so a card without it would fold
        // into "Earlier" instead of the week it was closed.
        var gh = new PretendGh(BoardResponse());

        await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        gh.Args.ShouldContain(argument => argument.StartsWith("query=")
            && argument.Contains("createdAt updatedAt closedAt"));
    }

    [Fact]
    public async Task GetBoardAsync_ClosedCard_CarriesGithubsClosingTimeUnchanged()
    {
        var gh = new PretendGh(BoardResponse());

        var board = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetBoardAsync("someone", 1);

        board.Columns[0].Cards[0].ClosedAt.ShouldBeNull();
        board.Columns[0].Cards[1].ClosedAt.ShouldBe("2025-12-20T10:11:12Z");
    }

    [Fact]
    public async Task GetArchivedItemsAsync_Always_AsksForTheArchivedItems()
    {
        // The board shows the archived count alone; the search reads the items behind it only when it opens.
        var gh = new PretendGh(ArchivedResponse());

        await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetArchivedItemsAsync("someone", 1);

        gh.Args.ShouldContain(argument => argument.StartsWith("query=")
            && argument.Contains("archivedStates: [ARCHIVED]"));
    }

    [Fact]
    public async Task GetArchivedItemsAsync_Issues_CarryTheirNumberTitleUrlAndRepository()
    {
        // A draft has no number and no link, so it is left out: an archived card cannot be drawn
        // without them.
        var gh = new PretendGh(ArchivedResponse());

        var items = await new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance)
            .GetArchivedItemsAsync("someone", 1);

        items.ShouldBe(
        [
            new ArchivedItem
            {
                Number = 9,
                Title = "Long done",
                Url = "https://github.com/owner/repo/issues/9",
                Repository = "owner/repo",
                State = "CLOSED",
            },
        ]);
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
                        "createdAt": "2026-01-02T03:04:05Z",
                        "updatedAt": "2026-02-03T04:05:06Z",
                        "closedAt": null,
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
                        "createdAt": "2025-11-12T13:14:15Z",
                        "updatedAt": "2025-12-13T14:15:16Z",
                        "closedAt": "2025-12-20T10:11:12Z",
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

    /// <summary>
    /// One GitHub answer to the archived read: an archived closed issue beside a draft, which has
    /// no number or link and must not reach the board's Done search.
    /// </summary>
    private static string ArchivedResponse() => """
        {
          "data": {
            "user": {
              "projectV2": {
                "items": {
                  "pageInfo": { "hasNextPage": false },
                  "nodes": [
                    {
                      "content": {
                        "__typename": "Issue",
                        "number": 9,
                        "title": "Long done",
                        "state": "CLOSED",
                        "url": "https://github.com/owner/repo/issues/9",
                        "repository": { "nameWithOwner": "owner/repo" }
                      }
                    },
                    {
                      "content": {
                        "__typename": "DraftIssue",
                        "title": "A draft"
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
