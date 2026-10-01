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
    /// One GitHub answer, under <c>data.user.projectV2</c>. A method rather than a constant because
    /// #87 will extend it with the project's url.
    /// </summary>
    private static string BoardResponse() => """
        {
          "data": {
            "user": {
              "projectV2": {
                "id": "PVT_board",
                "title": "A project",
                "field": {
                  "id": "PVTSSF_status",
                  "name": "Status",
                  "options": [
                    { "id": "f75ad846", "name": "Backlog" },
                    { "id": "aa11bb22", "name": "Done" }
                  ]
                },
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
