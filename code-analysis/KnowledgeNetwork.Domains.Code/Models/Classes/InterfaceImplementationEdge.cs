using KnowledgeNetwork.Domains.Code.Models.Classes.ClassEnums;
using KnowledgeNetwork.Domains.Code.Models.Common;

namespace KnowledgeNetwork.Domains.Code.Models.Classes;

/// <summary>
/// Represents an interface implementation relationship
/// </summary>
public class InterfaceImplementationEdge
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// ID of the class implementing the interface
    /// </summary>
    public string ClassId { get; set; } = string.Empty;

    public string InterfaceName { get; set; } = string.Empty;

    public string InterfaceFullName { get; set; } = string.Empty;

    public InterfaceImplementationType ImplementationType { get; set; } = InterfaceImplementationType.Direct;

    public bool IsExplicitImplementation { get; set; }

    public bool IsGenericInterface { get; set; }

    /// <summary>
    /// Generic type arguments if the interface is generic
    /// </summary>
    public List<string> GenericTypeArguments { get; set; } = [];

    public bool IsCrossAssembly { get; set; }

    public bool IsCrossNamespace { get; set; }

    /// <summary>
    /// Methods from this interface that are implemented
    /// </summary>
    public List<InterfaceMethodImplementation> ImplementedMethods { get; set; } = [];

    public CSharpLocationInfo? ImplementationLocation { get; set; }

    public Dictionary<string, object> Metadata { get; set; } = new();
}