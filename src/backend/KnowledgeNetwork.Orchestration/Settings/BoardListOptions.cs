namespace KnowledgeNetwork.Orchestration.Settings;

/// <summary>
/// The boards a person lists in Settings. Bound from the configuration root, where
/// <c>Boards</c> is the list.
/// </summary>
/// <remarks>
/// Read through <see cref="ListedBoards"/>, never directly, because only that decides what a file
/// with no list means. The list starts empty and is never pre-filled: binding adds to a list that
/// is already there.
/// </remarks>
public sealed class BoardListOptions
{
    public List<BoardEntry> Boards { get; set; } = [];
}
