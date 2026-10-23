using KnowledgeNetwork.Domains.Code.Models.Common;

namespace KnowledgeNetwork.Domains.Code.Models.ControlFlow;

/// <summary>
/// Information about an operation within a basic block
/// </summary>
public class CSharpOperationInfo
{
    /// <summary>
    /// Type of operation (assignment, method call, etc.)
    /// </summary>
    public string OperationKind { get; set; } = string.Empty;

    public string Syntax { get; set; } = string.Empty;

    /// <summary>
    /// Simplified human-readable description
    /// </summary>
    public string Summary { get; set; } = string.Empty;

    public CSharpLocationInfo? Location { get; set; }

    public bool MayThrow { get; set; }
}