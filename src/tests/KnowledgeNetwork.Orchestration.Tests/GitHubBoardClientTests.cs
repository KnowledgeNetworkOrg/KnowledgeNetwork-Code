using KnowledgeNetwork.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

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

    /// <summary>
    /// One GitHub answer, under <c>data.user.projectV2</c>, carrying two cards and the archived
    /// count GitHub reports. A method rather than a constant so a test can pick the count.
    /// </summary>
    private static string BoardResponse(int archivedCount = 7) => $$"""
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
                  "options": [
                    { "id": "f75ad846", "name": "Backlog" },
                    { "id": "aa11bb22", "name": "Done" }
                  ]
                },
                "archived": { "totalCount": {{archivedCount}} },
                "items": {
                  "pageInfo": { "hasNextPage": false },
                  "nodes": [
                    {
                      "id": "PVTI_card1",
                      "fieldValues": {
                        "nodes": [
                          { "name": "Backlog", "field": { "name": "Status" } }
                        ]
                      },
                      "content": {
                        "number": 1,
                        "title": "First",
                        "state": "OPEN",
                        "url": "https://github.com/owner/repo/issues/1",
                        "repository": { "nameWithOwner": "owner/repo" },
                        "labels": { "nodes": [{ "name": "bug" }] },
                        "assignees": { "nodes": [{ "login": "someone" }] }
                      }
                    },
                    {
                      "id": "PVTI_card2",
                      "fieldValues": {
                        "nodes": [
                          { "name": "Backlog", "field": { "name": "Status" } }
                        ]
                      },
                      "content": {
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
