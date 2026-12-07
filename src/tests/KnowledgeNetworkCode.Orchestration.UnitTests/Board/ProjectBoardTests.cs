using KnowledgeNetworkCode.Orchestration.Board;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Board;

/// <summary>
/// What a board works out for itself: the address of its archived items, built from the project's
/// own GitHub address, and the name of its column of cards with no Status.
/// </summary>
public sealed class ProjectBoardTests
{
    [Fact]
    public void ArchivedUrl_TrailingSlash_DoesNotDoubleUp()
    {
        var board = Board("https://github.com/users/someone/projects/1/");

        board.ArchivedUrl.ShouldBe("https://github.com/users/someone/projects/1/archive");
    }

    [Fact]
    public void ArchivedUrl_NoAddress_IsNull()
    {
        Board(null).ArchivedUrl.ShouldBeNull();
        Board("").ArchivedUrl.ShouldBeNull();
    }

    [Fact]
    public void UnsetColumnName_NoOptionOfThatName_IsNoStatus()
    {
        // The usual name, which the board page also knows as the column a drop clears.
        Board(null, ["Backlog", "Done"]).UnsetColumnName.ShouldBe(ProjectBoard.NoStatusColumnName);
    }

    [Fact]
    public void UnsetColumnName_OptionNamedNoStatus_NamesItApart()
    {
        // Columns are told apart by name, ignoring case, so the unset cards' column can't share one.
        Board(null, ["NO STATUS", "Done"]).UnsetColumnName.ShouldBe("No Status (unset)");
    }

    private static ProjectBoard Board(string? url, IReadOnlyList<string>? options = null) => new()
    {
        ProjectId = "PVT_board",
        Title = "A project",
        Url = url,
        Columns = [],
        FetchedAt = DateTimeOffset.UtcNow,
        StatusChoices = [.. (options ?? []).Select(name => new BoardStatusOption(name, name))],
    };
}
