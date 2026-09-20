using KnowledgeNetwork.Core.Models.Core;

namespace KnowledgeNetwork.Domains.Code.Models.Analysis;

/// <summary>
/// Result of C# Control Flow Graph analysis
/// </summary>
public class CSharpCfgAnalysisResult
{
    public bool Success { get; set; }

    public string LanguageId { get; set; } = "csharp";

    public List<string> Errors { get; set; } = new();

    /// <summary>
    /// All knowledge nodes extracted from CFG analysis (methods, basic blocks, operations)
    /// </summary>
    public List<KnowledgeNode> Nodes { get; set; } = new();

    /// <summary>
    /// All knowledge edges extracted from CFG analysis (control flow edges)
    /// </summary>
    public List<KnowledgeEdge> Edges { get; set; } = new();

    public TimeSpan? Duration { get; set; }

    /// <summary>
    /// Analysis metadata (metrics, statistics, configuration)
    /// </summary>
    public Dictionary<string, object?> Metadata { get; set; } = new();
}