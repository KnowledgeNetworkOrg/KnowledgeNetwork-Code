using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.Settings;

namespace KnowledgeNetwork.Orchestration.Tests.Support.Builders;

/// <summary>Makes the listed boards a test starts from.</summary>
internal static class ListedBoardsBuilder
{
    /// <summary>One listed board, writing nothing unless the test gives it a mapping.</summary>
    public static BoardEntry Entry(string owner, int number, StatusMappingOptions? mapping = null) => new()
    {
        Board = new BoardOptions { Owner = owner, ProjectNumber = number },
        StatusMapping = mapping ?? new StatusMappingOptions(),
    };

    /// <summary>The boards a person listed in Settings, in order.</summary>
    public static ListedBoards Listing(params BoardEntry[] entries) => new(
        new FixedOptions<BoardListOptions>(new BoardListOptions { Boards = [.. entries] }),
        new FixedOptions<BoardOptions>(new BoardOptions()),
        new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()));
}
