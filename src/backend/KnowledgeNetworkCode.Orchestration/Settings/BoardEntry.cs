using KnowledgeNetworkCode.Orchestration.Board;

namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>One board and the column names a run writes on it, as a project's shared file holds them.</summary>
/// <remarks>
/// The two sections sit together because a mapping names columns, and columns belong to one board.
/// </remarks>
public sealed class BoardEntry
{
    public BoardOptions Board { get; set; } = new();

    public StatusMappingOptions StatusMapping { get; set; } = new();
}
