using KnowledgeNetwork.Domains.Code.Models.Classes.ClassEnums;
using KnowledgeNetwork.Domains.Code.Models.Common;

namespace KnowledgeNetwork.Domains.Code.Models.Classes;

/// <summary>
/// Represents an inheritance relationship between classes (child : parent)
/// </summary>
public class InheritanceEdge
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// ID of the child class (inheriting class)
    /// </summary>
    public string ChildClassId { get; set; } = string.Empty;

    /// <summary>
    /// ID of the parent class (base class)
    /// </summary>
    public string ParentClassId { get; set; } = string.Empty;

    public string ParentClassName { get; set; } = string.Empty;

    public InheritanceType InheritanceType { get; set; } = InheritanceType.Class;

    public bool IsCrossAssembly { get; set; }

    public bool IsCrossNamespace { get; set; }

    /// <summary>
    /// Depth level in the inheritance hierarchy (0 = direct parent)
    /// </summary>
    public int HierarchyLevel { get; set; }

    public CSharpLocationInfo? InheritanceLocation { get; set; }

    public Dictionary<string, object> Metadata { get; set; } = new();
}