using KnowledgeNetwork.Domains.Code.Models.Common;

namespace KnowledgeNetwork.Domains.Code.Models.Classes;

/// <summary>
/// Represents a nested class relationship
/// </summary>
public class NestedClassEdge
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// ID of the containing (outer) class
    /// </summary>
    public string ContainerClassId { get; set; } = string.Empty;

    /// <summary>
    /// ID of the nested (inner) class
    /// </summary>
    public string NestedClassId { get; set; } = string.Empty;

    public string NestedClassName { get; set; } = string.Empty;

    /// <summary>
    /// Nesting level (1 = direct child, 2 = nested in nested, etc.)
    /// </summary>
    public int NestingLevel { get; set; } = 1;

    public string NestedClassVisibility { get; set; } = string.Empty;

    /// <summary>
    /// Whether the nested class has access to the container's private members
    /// </summary>
    public bool HasPrivateAccess { get; set; } = true;

    public bool IsStaticNested { get; set; }

    public string NestedClassType { get; set; } = string.Empty;

    public CSharpLocationInfo? NestingLocation { get; set; }

    public Dictionary<string, object> Metadata { get; set; } = new();
}