using KnowledgeNetwork.Orchestration.Board;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Settings;

/// <summary>The boards a person lists in Settings. The one answer to "which boards are listed".</summary>
/// <remarks>
/// Monitors rather than fixed values: a save takes effect without a restart.
/// <para>
/// <b>The old-file rule lives here and nowhere else.</b> A settings file from before the list
/// holds one <c>Board</c> and one <c>StatusMapping</c>. When <c>Boards</c> is missing or empty the
/// list is one entry built from them; an empty JSON array binds the same as a missing one, so
/// emptiness is the only test that works. Whenever <c>Boards</c> has an entry, it wins and any
/// leftover <c>Board</c> or <c>StatusMapping</c> is ignored.
/// </para>
/// </remarks>
public sealed class ListedBoards(
    IOptionsMonitor<BoardListOptions> list,
    IOptionsMonitor<BoardOptions> board,
    IOptionsMonitor<StatusMappingOptions> statusMapping)
{
    /// <summary>Every listed board, in the order a person listed them. Never empty.</summary>
    public IReadOnlyList<BoardEntry> All =>
        list.CurrentValue.Boards is { Count: > 0 } boards
            ? boards
            : [new BoardEntry { Board = board.CurrentValue, StatusMapping = statusMapping.CurrentValue }];

    /// <summary>The board read when no board is picked.</summary>
    public BoardEntry First => All[0];

    /// <summary>The entry for the same board, or null when it is not listed.</summary>
    public BoardEntry? Find(string owner, int projectNumber) =>
        All.FirstOrDefault(entry => entry.Board.IsSameBoard(owner, projectNumber));
}
