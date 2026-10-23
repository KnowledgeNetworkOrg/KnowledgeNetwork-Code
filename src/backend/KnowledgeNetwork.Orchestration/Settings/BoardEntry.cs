using KnowledgeNetwork.Orchestration.Board;

namespace KnowledgeNetwork.Orchestration.Settings;

/// <summary>One board a person lists in Settings, with the column names a run writes on it.</summary>
/// <remarks>
/// The two sections sit together because a mapping names columns, and columns belong to one board.
/// </remarks>
public sealed class BoardEntry
{
    public BoardOptions Board { get; set; } = new();

    public StatusMappingOptions StatusMapping { get; set; } = new();
}
