using KnowledgeNetwork.Orchestration.Board;

namespace KnowledgeNetwork.Orchestration.Settings;

/// <summary>The boards a project's shared file names. The one answer to "which boards are listed".</summary>
/// <remarks>
/// The list is the projects this computer serves, in the order it lists them, each with the board
/// read from its own <c>.kncode/settings.json</c>. A project left out for naming a board another
/// project already names contributes nothing. When no project gives a board, the shipped board is
/// the list, with an empty mapping.
/// </remarks>
public sealed class ListedBoards(IListedProjects projects, BoardOptions shippedBoard)
{
    /// <summary>Every listed board, in the order the projects are listed. Never empty.</summary>
    public IReadOnlyList<BoardEntry> All =>
        projects.All
            .Where(project => project.Key is not null)
            .Select(project => project.Entry!)
            .ToList() is { Count: > 0 } boards
            ? boards
            : [new BoardEntry
            {
                Board = new BoardOptions
                {
                    Owner = shippedBoard.Owner,
                    ProjectNumber = shippedBoard.ProjectNumber,
                },
                StatusMapping = new StatusMappingOptions(),
            }];

    /// <summary>The board read when no board is picked.</summary>
    public BoardEntry First => All[0];

    /// <summary>The entry for the same board, or null when it is not listed.</summary>
    public BoardEntry? Find(string owner, int projectNumber) =>
        All.FirstOrDefault(entry => entry.Board.IsSameBoard(owner, projectNumber));
}
