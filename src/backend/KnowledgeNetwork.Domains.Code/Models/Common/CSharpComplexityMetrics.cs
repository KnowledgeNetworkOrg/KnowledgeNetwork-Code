namespace KnowledgeNetwork.Domains.Code.Models.Common;

/// <summary>
/// Complexity metrics for a control flow graph
/// </summary>
public class CSharpComplexityMetrics
{
    /// <summary>
    /// Cyclomatic complexity (number of decision points + 1)
    /// </summary>
    public int CyclomaticComplexity { get; set; }

    public int BlockCount { get; set; }

    public int EdgeCount { get; set; }

    /// <summary>
    /// Number of decision points (conditional branches)
    /// </summary>
    public int DecisionPoints { get; set; }

    public int LoopCount { get; set; }

    /// <summary>
    /// Maximum depth of nested conditions
    /// </summary>
    public int MaxNestingDepth { get; set; }

    public bool HasExceptionHandling { get; set; }
}