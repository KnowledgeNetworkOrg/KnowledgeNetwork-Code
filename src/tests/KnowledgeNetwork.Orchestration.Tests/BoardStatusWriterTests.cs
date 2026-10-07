using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Moving a card on somebody's project board.
/// </summary>
/// <remarks>
/// The subject here is a translation. A person picks a column by the name they can see; GitHub
/// will only move a card if it is handed an identifier nobody has ever looked at. Everything worth
/// testing is about that gap — that the right identifier is sent, that a name the board does not
/// offer sends nothing at all, and that the translation is not paid for once per card.
/// <para>
/// Archiving needs no translation, only the project's id, so its tests check what is sent and that
/// the read is shared.
/// </para>
/// </remarks>
public sealed class BoardStatusWriterTests
{
    private const string Item = "PVTI_lAHOAn99mM4BdoR7zg5tSSE";

    [Fact]
    public async Task MoveAsync_ColumnName_SendsOptionId()
    {
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        Assert.True(await writer.MoveAsync(Item, "In review"));

        var sent = Assert.Single(gh.Calls);

        Assert.Contains("project=PVT_board", sent);
        Assert.Contains($"item={Item}", sent);
        Assert.Contains("field=PVTSSF_status", sent);

        // The identifier of the option called "In review" — never the name, which GitHub refuses.
        Assert.Contains("option=df73e18b", sent);

        Assert.Contains(sent, argument => argument.Contains("updateProjectV2ItemFieldValue"));
        Assert.Equal(1, boards.Reads);
    }

    [Fact]
    public async Task MoveAsync_ColumnNameOddlyTyped_StillMatches()
    {
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        Assert.True(await writer.MoveAsync(Item, "  in REVIEW "));
        Assert.Contains("option=df73e18b", Assert.Single(gh.Calls));
    }

    [Fact]
    public async Task MoveAsync_UnknownColumn_SendsNothing()
    {
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        // A column that was renamed or never existed. This is a settings mistake, and the settings
        // page already says so; what matters here is that nothing is guessed and nothing is sent.
        Assert.False(await writer.MoveAsync(Item, "Awaiting Triage"));
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public async Task MoveAsync_TwoMoves_ReadsBoardOnce()
    {
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        await writer.MoveAsync(Item, "In progress");
        await writer.MoveAsync(Item, "In review");

        // Which column is which changes about as often as somebody redesigns their board. Paying a
        // whole board read per card would make every run slower for a fact that does not move.
        Assert.Equal(1, boards.Reads);
        Assert.Equal(2, gh.Calls.Count);
    }

    [Fact]
    public async Task MoveAsync_ColumnNotSeenBefore_ReadsBoardAgain()
    {
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        await writer.MoveAsync(Item, "In review");

        // Somebody adds a column while the tool is running. A remembered answer would make a
        // correct setting silently do nothing, which is the worst way for this to be wrong.
        boards.Board = Board([
            new BoardStatusOption("47fc9ee4", "In progress"),
            new BoardStatusOption("df73e18b", "In review"),
            new BoardStatusOption("aa11bb22", "Blocked"),
        ]);

        Assert.True(await writer.MoveAsync(Item, "Blocked"));
        Assert.Equal(2, boards.Reads);
        Assert.Contains("option=aa11bb22", gh.Calls[^1]);
    }

    [Fact]
    public async Task MoveAsync_NoStatusField_ReturnsFalse()
    {
        // Returns false rather than throwing: a project with no status field is a settings
        // problem, not a reason to stop a run.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        boards.Board = new ProjectBoard
        {
            ProjectId = "PVT_board",
            Title = "A project with no columns",
            Columns = [],
            FetchedAt = DateTimeOffset.UtcNow,
        };

        Assert.False(await writer.MoveAsync(Item, "In review"));
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public async Task ArchiveAsync_Card_SendsProjectAndItemIds()
    {
        // Archiving is a change to somebody's board, so what it sends has to be exactly right:
        // the project and the item, and nothing about a column.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        Assert.True(await writer.ArchiveAsync(Item));

        var sent = Assert.Single(gh.Calls);

        Assert.Contains("project=PVT_board", sent);
        Assert.Contains($"item={Item}", sent);
        Assert.Contains(sent, argument => argument.Contains("archiveProjectV2Item"));
        Assert.DoesNotContain(sent, argument => argument.StartsWith("field=")
            || argument.StartsWith("option="));
        Assert.Equal(1, boards.Reads);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ArchiveAsync_BlankItemId_SendsNothing(string itemId)
    {
        // A blank id names no card, so there is nothing to archive and nothing to send.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        Assert.False(await writer.ArchiveAsync(itemId));
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public async Task ArchiveAsync_NoStatusField_SendsNothing()
    {
        // A project with no Status field is a settings problem this tool cannot draw at all, so
        // archiving refuses it rather than reading a board it could never show.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        boards.Board = new ProjectBoard
        {
            ProjectId = "PVT_board",
            Title = "A project with no columns",
            Columns = [],
            FetchedAt = DateTimeOffset.UtcNow,
        };

        Assert.False(await writer.ArchiveAsync(Item));
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public async Task ArchiveAsync_CardGone_ThrowsCardNotFound()
    {
        // Archiving a card deleted on GitHub is a 404 saying so, not GitHub's failure.
        var writer = Writer(new AnsweringGh(_ => throw NotFound(Item)), out _);

        var caught = await Assert.ThrowsAsync<BoardCardNotFoundException>(() => writer.ArchiveAsync(Item));

        Assert.Equal(Item, caught.ItemId);
        Assert.False(caught.IsAfterCard);
    }

    [Fact]
    public async Task ArchiveAsync_AfterMove_ReadsBoardOnce()
    {
        // Archiving needs the project id, which moving's own board read already resolved, so the
        // two share one read rather than paying for another.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        await writer.MoveAsync(Item, "In review");

        Assert.True(await writer.ArchiveAsync(Item));
        Assert.Equal(2, gh.Calls.Count);
        Assert.Equal(1, boards.Reads);
    }

    [Fact]
    public async Task MoveAsync_AfterItem_SendsPositionAfterIt()
    {
        // A drag inside a column is a reorder, and GitHub keeps that order on the project item.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        Assert.True(await writer.MoveAsync(Item, "In review", "PVTI_prev"));

        Assert.Equal(2, gh.Calls.Count);

        var placed = gh.Calls[0];

        Assert.Contains("project=PVT_board", placed);
        Assert.Contains($"item={Item}", placed);
        Assert.Contains("after=PVTI_prev", placed);
        Assert.Contains(placed, argument => argument.Contains("updateProjectV2ItemPosition"));
    }

    [Fact]
    public async Task MoveAsync_NoAfter_SendsPositionAtTop()
    {
        // Dropping a card first in its column is as ordinary as dropping it after another.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        Assert.True(await writer.MoveAsync(Item, "In review", (string?)null));

        Assert.Equal(2, gh.Calls.Count);

        var placed = gh.Calls[0];

        Assert.DoesNotContain(placed, argument => argument.StartsWith("after="));
        Assert.Contains(placed, argument => argument.Contains("updateProjectV2ItemPosition"));
    }

    [Fact]
    public async Task MoveAsync_NewColumn_WritesPositionBeforeStatus()
    {
        // A failure between the two then leaves the card in its column, so "not moved" is true.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        Assert.True(await writer.MoveAsync(Item, "In review", "PVTI_prev"));

        Assert.Collection(
            gh.Calls,
            placed => Assert.Contains(placed, argument => argument.Contains("updateProjectV2ItemPosition")),
            moved => Assert.Contains(moved, argument => argument.Contains("updateProjectV2ItemFieldValue")));
    }

    [Fact]
    public async Task MoveAsync_PositionFails_ThrowsWithoutWritingStatus()
    {
        // The 502 the person sees says the card did not move, which is only true if it did not.
        var gh = new AnsweringGh(args => args.Any(argument => argument.Contains("updateProjectV2ItemPosition"))
            ? throw new GitHubCliException("Could not resolve to a node with the global id of 'PVTI_prev'")
            : "{}");
        var writer = Writer(gh, out _);

        var caught = await Assert.ThrowsAsync<GitHubCliException>(
            () => writer.MoveAsync(Item, "In review", "PVTI_prev"));

        Assert.Contains("PVTI_prev", caught.Message);
        Assert.DoesNotContain(gh.Calls, call => call.Any(argument => argument.Contains("updateProjectV2ItemFieldValue")));
    }

    [Fact]
    public async Task MoveAsync_CardGone_ThrowsCardNotFound()
    {
        // A card deleted on GitHub since the board was drawn is a 404 the person can act on, not a 502.
        var gh = PositionNotFound(Item);
        var writer = Writer(gh, out _);

        var caught = await Assert.ThrowsAsync<BoardCardNotFoundException>(
            () => writer.MoveAsync(Item, "In review", "PVTI_prev"));

        Assert.Equal(Item, caught.ItemId);
        Assert.False(caught.IsAfterCard);
        Assert.DoesNotContain(gh.Calls, call => call.Any(argument => argument.Contains("updateProjectV2ItemFieldValue")));
    }

    [Fact]
    public async Task MoveAsync_AfterCardGone_ThrowsAfterCardNotFound()
    {
        // The moved card is still there, so the person is told it was the one it was dropped after.
        var gh = PositionNotFound("PVTI_prev");
        var writer = Writer(gh, out _);

        var caught = await Assert.ThrowsAsync<BoardCardNotFoundException>(
            () => writer.MoveAsync(Item, "In review", "PVTI_prev"));

        Assert.Equal("PVTI_prev", caught.ItemId);
        Assert.True(caught.IsAfterCard);
        Assert.DoesNotContain(gh.Calls, call => call.Any(argument => argument.Contains("updateProjectV2ItemFieldValue")));
    }

    [Fact]
    public async Task MoveAsync_NotFoundNamesNoCard_ThrowsGitHubsSentence()
    {
        // The mutation names the project too, and a missing project is not a missing card.
        var writer = Writer(PositionNotFound("PVT_board"), out _);

        var caught = await Assert.ThrowsAsync<GitHubCliException>(
            () => writer.MoveAsync(Item, "In review", "PVTI_prev"));

        Assert.Contains("PVT_board", caught.Message);
    }

    [Fact]
    public async Task MoveAsync_NullStatus_WritesOnlyPosition()
    {
        // A reorder keeps its column, which may be one the Status field no longer offers.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        Assert.True(await writer.MoveAsync(Item, null, "PVTI_prev"));

        var placed = Assert.Single(gh.Calls);

        Assert.Contains(placed, argument => argument.Contains("updateProjectV2ItemPosition"));
    }

    [Fact]
    public async Task MoveAsync_NoStatusColumn_ClearsStatus()
    {
        // No Status is drawn by this tool and offered by no option, so it is reached by clearing.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        Assert.True(await writer.MoveAsync(Item, ProjectBoard.NoStatusColumnName, null));

        Assert.Equal(2, gh.Calls.Count);

        var cleared = gh.Calls[1];

        Assert.Contains(cleared, argument => argument.Contains("clearProjectV2ItemFieldValue"));
        Assert.Contains("field=PVTSSF_status", cleared);
        Assert.DoesNotContain(cleared, argument => argument.StartsWith("option="));
        Assert.Equal(1, boards.Reads);
    }

    [Fact]
    public async Task MoveAsync_NoStatusColumnOddlyTyped_ClearsStatus()
    {
        // The column is matched as every other column is, so its name's case and spaces don't count.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        Assert.True(await writer.MoveAsync(Item, "  no STATUS ", null));

        Assert.Contains(gh.Calls[^1], argument => argument.Contains("clearProjectV2ItemFieldValue"));
    }

    [Fact]
    public async Task MoveAsync_NoStatusColumnNoStatusField_SendsNothing()
    {
        // With no Status field there is nothing to clear, and a place alone would be half a move.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        boards.Board = new ProjectBoard
        {
            ProjectId = "PVT_board",
            Title = "A project with no columns",
            Columns = [],
            FetchedAt = DateTimeOffset.UtcNow,
        };

        Assert.False(await writer.MoveAsync(Item, ProjectBoard.NoStatusColumnName, null));
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public async Task MoveAsync_RealNoStatusOption_SetsIt()
    {
        // A person may name a real option "No Status"; a drop there sets it rather than clearing.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        boards.Board = Board([
            new BoardStatusOption("f75ad846", "Backlog"),
            new BoardStatusOption("0b5e7a11", "no status"),
        ]);

        Assert.True(await writer.MoveAsync(Item, ProjectBoard.NoStatusColumnName, null));

        Assert.Contains("option=0b5e7a11", gh.Calls[^1]);
        Assert.DoesNotContain(gh.Calls, call => call.Any(argument => argument.Contains("clearProjectV2ItemFieldValue")));
    }

    [Fact]
    public async Task MoveAsync_RealNoStatusRenamedSince_ClearsStatus()
    {
        // Once the real option is renamed, No Status names the column of unset cards again, and a
        // drop there must clear rather than set the renamed option from the last read.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        boards.Board = Board([
            new BoardStatusOption("f75ad846", "Backlog"),
            new BoardStatusOption("0b5e7a11", "No Status"),
        ]);
        await writer.MoveAsync(Item, "Backlog", null);

        boards.Board = Board([
            new BoardStatusOption("f75ad846", "Backlog"),
            new BoardStatusOption("0b5e7a11", "Waiting"),
        ]);

        Assert.True(await writer.MoveAsync(Item, ProjectBoard.NoStatusColumnName, null));

        Assert.Contains(gh.Calls[^1], argument => argument.Contains("clearProjectV2ItemFieldValue"));
        Assert.DoesNotContain("option=0b5e7a11", gh.Calls[^1]);
        Assert.Equal(2, boards.Reads);
    }

    [Fact]
    public async Task MoveAsync_RealNoStatusAddedSince_ClearsStatus()
    {
        // Once a real No Status option is added, the board names its column of unset cards apart.
        // The last read does not know that name yet, and the first drop there must still clear.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        boards.Board = Board([new BoardStatusOption("f75ad846", "Backlog")]);
        await writer.MoveAsync(Item, "Backlog", null);

        boards.Board = Board([
            new BoardStatusOption("f75ad846", "Backlog"),
            new BoardStatusOption("0b5e7a11", "No Status"),
        ]);

        Assert.True(await writer.MoveAsync(Item, boards.Board.UnsetColumnName, null));

        Assert.Contains(gh.Calls[^1], argument => argument.Contains("clearProjectV2ItemFieldValue"));
        Assert.DoesNotContain("option=0b5e7a11", gh.Calls[^1]);
        Assert.Equal(2, boards.Reads);
    }

    [Fact]
    public async Task MoveAsync_ColumnRenamedAndNameReused_SetsTheNewOption()
    {
        // "In review" renamed "QA" and a new "In review" added: the drop goes where the board now
        // draws that name, not to the option the last read had under it.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        await writer.MoveAsync(Item, "In review", null);

        boards.Board = Board([
            new BoardStatusOption("df73e18b", "QA"),
            new BoardStatusOption("c0ffee00", "In review"),
        ]);

        Assert.True(await writer.MoveAsync(Item, "In review", null));

        Assert.Contains("option=c0ffee00", gh.Calls[^1]);
    }

    [Fact]
    public async Task MoveAsync_UnsetColumnBesideRealNoStatus_ClearsStatus()
    {
        // Beside a real "No Status" option the board names its column of unset cards apart, and a
        // drop there still clears, as a drop into the board's usual No Status does.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        boards.Board = Board([
            new BoardStatusOption("f75ad846", "Backlog"),
            new BoardStatusOption("0b5e7a11", "no status"),
        ]);

        Assert.True(await writer.MoveAsync(Item, boards.Board.UnsetColumnName, null));

        Assert.Contains(gh.Calls[^1], argument => argument.Contains("clearProjectV2ItemFieldValue"));
        Assert.DoesNotContain(gh.Calls, call => call.Any(argument => argument.StartsWith("option=")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task MoveAsync_BlankStatus_SendsNothing(string status)
    {
        // A blank column names none, and is not a way of saying "stay put", which is null.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        Assert.False(await writer.MoveAsync(Item, status, "PVTI_prev"));
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public async Task MoveAsync_NewColumn_WritesBothToOneProject()
    {
        // Half a move on one project and half on another would be worse than either.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        Assert.True(await writer.MoveAsync(Item, "In review", "PVTI_prev"));

        Assert.All(gh.Calls, call => Assert.Contains("project=PVT_board", call));
        Assert.Equal(1, boards.Reads);
    }

    [Fact]
    public async Task MoveAsync_UnknownColumn_SendsNoPosition()
    {
        // A card placed but not moved would sit at a spot in its old column nobody chose.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        Assert.False(await writer.MoveAsync(Item, "Awaiting Triage", "PVTI_prev"));
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public async Task CloseIssueAsync_IssueOnThisBoard_SendsCloseCompleted()
    {
        // Done closes the issue, and GitHub records why it closed.
        var gh = new AnsweringGh(_ => ItemAnswer("PVT_board", AnIssue));
        var writer = Writer(gh, out _);

        Assert.True(await writer.CloseIssueAsync(Item));

        Assert.Contains($"item={Item}", gh.Calls[0]);
        Assert.Equal(["issue", "close", "218", "--repo", "someone/repo", "--reason", "completed"], gh.Calls[^1]);
    }

    [Fact]
    public async Task ReopenIssueAsync_IssueOnThisBoard_SendsReopen()
    {
        // Taking a card out of Done reopens the issue it closed.
        var gh = new AnsweringGh(_ => ItemAnswer("PVT_board", AnIssue));
        var writer = Writer(gh, out _);

        Assert.True(await writer.ReopenIssueAsync(Item));

        Assert.Contains($"item={Item}", gh.Calls[0]);
        Assert.Equal(["issue", "reopen", "218", "--repo", "someone/repo"], gh.Calls[^1]);
    }

    [Theory]
    [MemberData(nameof(NotAnIssueOnThisBoard))]
    public async Task CloseIssueAsync_NotAnIssueOnThisBoard_SendsNoCommand(string answer)
    {
        // Any page can POST an item id here, so it may close only what this board shows as an issue.
        var gh = new AnsweringGh(_ => answer);
        var writer = Writer(gh, out _);

        Assert.False(await writer.CloseIssueAsync(Item));
        Assert.DoesNotContain(gh.Calls, call => call[0] == "issue");
    }

    [Theory]
    [MemberData(nameof(NotAnIssueOnThisBoard))]
    public async Task ReopenIssueAsync_NotAnIssueOnThisBoard_SendsNoCommand(string answer)
    {
        // Any page can POST an item id here, so it may reopen only what this board shows as an issue.
        var gh = new AnsweringGh(_ => answer);
        var writer = Writer(gh, out _);

        Assert.False(await writer.ReopenIssueAsync(Item));
        Assert.DoesNotContain(gh.Calls, call => call[0] == "issue");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CloseIssueAsync_BlankItemId_SendsNothing(string itemId)
    {
        // A blank id names no card, so there is nothing to look up and nothing to close.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        Assert.False(await writer.CloseIssueAsync(itemId));
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public async Task CloseIssueAsync_UnknownItem_ThrowsCardNotFound()
    {
        // A deleted or made-up item id names no card, so the person is told that, not that GitHub failed.
        var gh = new AnsweringGh(_ => throw NotFound(Item));
        var writer = Writer(gh, out _);

        var caught = await Assert.ThrowsAsync<BoardCardNotFoundException>(() => writer.CloseIssueAsync(Item));
        Assert.Equal(Item, caught.ItemId);
        Assert.DoesNotContain(gh.Calls, call => call[0] == "issue");
    }

    [Fact]
    public async Task ReopenIssueAsync_UnknownItem_ThrowsCardNotFound()
    {
        // The reopen is offered from the popup, where the card may since have been deleted.
        var gh = new AnsweringGh(_ => throw NotFound(Item));
        var writer = Writer(gh, out _);

        await Assert.ThrowsAsync<BoardCardNotFoundException>(() => writer.ReopenIssueAsync(Item));
        Assert.DoesNotContain(gh.Calls, call => call[0] == "issue");
    }

    [Fact]
    public async Task CloseIssueAsync_GitHubRefuses_ThrowsItsSentence()
    {
        // A refusal is an ordinary error carrying GitHub's sentence, so the caller can show it.
        var writer = Writer(new RefusingGh("Resource not accessible by integration"), out _);

        var caught = await Assert.ThrowsAsync<GitHubCliException>(() => writer.CloseIssueAsync(Item));

        Assert.Contains("Resource not accessible by integration", caught.Message);
    }

    [Fact]
    public async Task ReopenIssueAsync_GitHubRefuses_ThrowsItsSentence()
    {
        // The reopen is offered from the popup, and its refusal has to reach the same notice.
        var writer = Writer(new RefusingGh("Could not resolve to an issue"), out _);

        var caught = await Assert.ThrowsAsync<GitHubCliException>(() => writer.ReopenIssueAsync(Item));

        Assert.Contains("Could not resolve to an issue", caught.Message);
    }

    private const string AnIssue = """
        { "__typename": "Issue", "number": 218, "repository": { "nameWithOwner": "someone/repo" } }
        """;

    /// <summary>
    /// A pull request, a draft, an issue on another project, and the id of something that is not a
    /// project item, which the item query's fragment answers with an empty node.
    /// </summary>
    public static TheoryData<string> NotAnIssueOnThisBoard =>
    [
        ItemAnswer("PVT_board", """{ "__typename": "PullRequest" }"""),
        ItemAnswer("PVT_board", """{ "__typename": "DraftIssue" }"""),
        ItemAnswer("PVT_elsewhere", AnIssue),
        """{ "data": { "node": {} } }""",
    ];

    /// <summary>What the runner raises when gh reports a GraphQL NOT_FOUND for <paramref name="id"/>.</summary>
    private static GitHubCliException NotFound(string id) => new(
        $"The GitHub CLI exited with code 1: gh: Could not resolve to a node with the global id of '{id}'",
        notFound: true,
        notFoundIds: [id]);

    /// <summary>A GitHub CLI whose position mutation finds no node <paramref name="id"/>.</summary>
    private static AnsweringGh PositionNotFound(string id) =>
        new(args => args.Any(argument => argument.Contains("updateProjectV2ItemPosition"))
            ? throw NotFound(id)
            : "{}");

    /// <summary>GitHub's answer to the writer's item query, for an item on <paramref name="project"/>.</summary>
    private static string ItemAnswer(string project, string content) =>
        $$"""{ "data": { "node": { "project": { "id": "{{project}}" }, "content": {{content}} } } }""";

    /// <summary>A GitHub CLI that records each call and answers it as the test says.</summary>
    private sealed class AnsweringGh(Func<IReadOnlyList<string>, string> answer) : IGhCliRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<string> RunAsync(
            IReadOnlyList<string> args,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(args);

            return Task.FromResult(answer(args));
        }
    }

    /// <summary>A GitHub CLI that always fails, with the sentence GitHub would have given.</summary>
    private sealed class RefusingGh(string message) : IGhCliRunner
    {
        public Task<string> RunAsync(
            IReadOnlyList<string> args,
            CancellationToken cancellationToken = default) =>
            throw new GitHubCliException(message);
    }

    private static IBoardStatusWriter Writer(IGhCliRunner gh, out PretendBoards boards)
    {
        boards = new PretendBoards(Board([
            new BoardStatusOption("f75ad846", "Backlog"),
            new BoardStatusOption("47fc9ee4", "In progress"),
            new BoardStatusOption("df73e18b", "In review"),
        ]));

        return new BoardStatusWriter(
            gh,
            boards,
            new FixedOptions<BoardOptions>(new BoardOptions { Owner = "someone", ProjectNumber = 2 }),
            NullLogger<BoardStatusWriter>.Instance);
    }

    private static ProjectBoard Board(IReadOnlyList<BoardStatusOption> options) => new()
    {
        ProjectId = "PVT_board",
        Title = "A project",
        Columns = [],
        FetchedAt = DateTimeOffset.UtcNow,
        StatusFieldId = "PVTSSF_status",
        StatusChoices = options,
    };
}
