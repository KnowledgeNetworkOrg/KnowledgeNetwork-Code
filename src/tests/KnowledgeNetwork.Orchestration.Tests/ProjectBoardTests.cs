using KnowledgeNetwork.Orchestration.Board;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The address of a project's archived items, built from the project's own GitHub address.
/// </summary>
public sealed class ProjectBoardTests
{
    [Fact]
    public void ArchivedUrl_TrailingSlash_DoesNotDoubleUp()
    {
        var board = Board("https://github.com/users/someone/projects/1/");

        Assert.Equal("https://github.com/users/someone/projects/1/archive", board.ArchivedUrl);
    }

    [Fact]
    public void ArchivedUrl_NoAddress_IsNull()
    {
        Assert.Null(Board(null).ArchivedUrl);
        Assert.Null(Board("").ArchivedUrl);
    }

    private static ProjectBoard Board(string? url) => new()
    {
        ProjectId = "PVT_board",
        Title = "A project",
        Url = url,
        Columns = [],
        FetchedAt = DateTimeOffset.UtcNow,
    };
}
