using KnowledgeNetworkCode.Orchestration.Board;

namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>The boards a project's shared file names. The one answer to "which boards are listed".</summary>
/// <remarks>
/// The list is the projects this computer serves, in the order it lists them, each with the board
/// read from its own shared file at the branch this computer picks. A project left out for naming a
/// board another project already names contributes nothing. When no project gives a board, the
/// shipped board is the list, with an empty mapping.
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

    /// <summary>Whether any project's picked branch is missing on GitHub.</summary>
    public bool AnyRefusing =>
        projects.All.Any(project => project.MissingBranch is not null);

    /// <summary>
    /// The missing-branch sentence when a refusing project's earlier board is this one and no
    /// healthy listed project names the same board; otherwise null.
    /// </summary>
    public string? RefusalFor(string owner, int projectNumber)
    {
        var all = projects.All;

        if (all.Any(project => project.Key is not null
                               && project.Entry is not null
                               && project.Entry.Board.IsSameBoard(owner, projectNumber)))
        {
            return null;
        }

        return all.FirstOrDefault(project =>
                project.MissingBranch is not null
                && project.EarlierBoard is { } earlier
                && earlier.Number == projectNumber
                && string.Equals(earlier.Owner.Trim(), owner.Trim(), StringComparison.OrdinalIgnoreCase))
            ?.Problem;
    }

    /// <summary>
    /// Every owner the picker offers: each listed board's, and a refusing project's from its
    /// earlier board, so the board can still be reached to read the sentence.
    /// </summary>
    public IEnumerable<string> Owners =>
        All.Select(entry => entry.Board.Owner.Trim())
            .Concat(projects.All
                .Where(project => project.MissingBranch is not null)
                .Select(project => project.EarlierBoard?.Owner.Trim() ?? ""))
            .Where(owner => owner.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);
}
