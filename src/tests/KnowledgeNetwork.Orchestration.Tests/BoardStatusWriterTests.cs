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
