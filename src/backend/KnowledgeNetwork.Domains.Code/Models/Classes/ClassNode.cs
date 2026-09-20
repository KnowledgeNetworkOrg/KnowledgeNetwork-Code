using KnowledgeNetwork.Domains.Code.Models.Classes.ClassEnums;
using KnowledgeNetwork.Domains.Code.Models.Common;

namespace KnowledgeNetwork.Domains.Code.Models.Classes;

/// <summary>
/// Represents a class node in a class relationship graph
/// </summary>
public class ClassNode
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// Class name (without namespace)
    /// </summary>
    public string Name { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    public string Namespace { get; set; } = string.Empty;

    public ClassVisibility Visibility { get; set; } = ClassVisibility.Internal;

    public ClassType ClassType { get; set; } = ClassType.Class;

    public bool IsStatic { get; set; }

    public bool IsAbstract { get; set; }

    public bool IsSealed { get; set; }

    public bool IsPartial { get; set; }

    public bool IsNested { get; set; }

    public bool IsGeneric { get; set; }

    /// <summary>
    /// Generic type parameters if any
    /// </summary>
    public List<string> GenericTypeParameters { get; set; } = [];

    /// <summary>
    /// Direct base class name (if any)
    /// </summary>
    public string? BaseClassName { get; set; }

    /// <summary>
    /// Interfaces implemented directly by this class
    /// </summary>
    public List<string> ImplementedInterfaces { get; set; } = [];

    public ClassMemberSummary MemberSummary { get; set; } = new();

    public CSharpLocationInfo? Location { get; set; }

    public ClassComplexityMetrics Metrics { get; set; } = new();

    public Dictionary<string, object> Metadata { get; set; } = new();
}