using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Settings;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Builders;

/// <summary>Makes the listed boards a test starts from.</summary>
internal static class ListedBoardsBuilder
{
    /// <summary>One listed board, writing nothing unless the test gives it a mapping.</summary>
    public static BoardEntry Entry(string owner, int number, StatusMappingOptions? mapping = null) => new()
    {
        Board = new BoardOptions { Owner = owner, ProjectNumber = number },
        StatusMapping = mapping ?? new StatusMappingOptions(),
    };

    /// <summary>One project whose shared file names a board.</summary>
    public static ListedProject Project(BoardEntry entry, string? path = null) => new()
    {
        Path = path ?? $"/projects/{entry.Board.Owner}-{entry.Board.ProjectNumber}",
        SharedFile = "/projects/.kncode/settings.json",
        PersonalFile = "/projects/.kncode/settings.local.json",
        Entry = entry,
        Key = new ProjectKey(entry.Board.Owner, entry.Board.ProjectNumber),
    };

    /// <summary>One project whose shared file names a board at a branch that is missing.</summary>
    public static ListedProject Refusing(string owner, int number) => new()
    {
        Path = $@"C:\projects\{owner}-{number}",
        SharedFile = "owner/name at gone: .kncode/settings.json",
        PersonalFile = @"C:\projects\.kncode\settings.local.json",
        Problem = "gone is not a branch of owner/name on GitHub. Pick another branch.",
        MissingBranch = "gone",
        EarlierBoard = new ProjectKey(owner, number),
    };

    /// <summary>The boards listed projects name, in order.</summary>
    public static ListedBoards Listing(params BoardEntry[] entries) => new(
        new FixedListedProjects([.. entries.Select(entry => Project(entry))]),
        new BoardOptions());
}
