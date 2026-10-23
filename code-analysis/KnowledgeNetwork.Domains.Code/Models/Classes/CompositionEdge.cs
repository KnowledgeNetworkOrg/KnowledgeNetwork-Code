using KnowledgeNetwork.Domains.Code.Models.Classes.ClassEnums;
using KnowledgeNetwork.Domains.Code.Models.Common;

namespace KnowledgeNetwork.Domains.Code.Models.Classes;

/// <summary>
/// Represents a composition or aggregation relationship between classes
/// </summary>
public class CompositionEdge
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// ID of the containing/owning class
    /// </summary>
    public string ContainerClassId { get; set; } = string.Empty;

    /// <summary>
    /// ID or name of the contained class
    /// </summary>
    public string ContainedClassId { get; set; } = string.Empty;

    public string ContainedClassName { get; set; } = string.Empty;

    /// <summary>
    /// Name of the field/property that creates this relationship
    /// </summary>
    public string MemberName { get; set; } = string.Empty;

    public CompositionType CompositionType { get; set; } = CompositionType.Aggregation;

    /// <summary>
    /// How the contained object is accessed (field, property, collection, etc.)
    /// </summary>
    public CompositionAccessType AccessType { get; set; } = CompositionAccessType.Field;

    public CompositionMultiplicity Multiplicity { get; set; } = CompositionMultiplicity.One;

    public bool IsNullable { get; set; }

    public bool IsReadonly { get; set; }

    public bool IsGenericType { get; set; }

    /// <summary>
    /// Generic type arguments if applicable
    /// </summary>
    public List<string> GenericTypeArguments { get; set; } = [];

    public string MemberVisibility { get; set; } = string.Empty;

    public CSharpLocationInfo? CompositionLocation { get; set; }

    public Dictionary<string, object> Metadata { get; set; } = new();
}