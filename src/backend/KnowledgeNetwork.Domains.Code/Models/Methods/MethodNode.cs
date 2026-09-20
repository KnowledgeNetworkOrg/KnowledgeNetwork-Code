using KnowledgeNetwork.Domains.Code.Models.Common;
using KnowledgeNetwork.Domains.Code.Models.Enums;

namespace KnowledgeNetwork.Domains.Code.Models.Methods;

/// <summary>
/// Represents a method node in a method relationship graph
/// </summary>
public class MethodNode
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// Method name (without parameters)
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Full method signature including parameters
    /// </summary>
    public string Signature { get; set; } = string.Empty;

    public string ReturnType { get; set; } = string.Empty;

    public MethodVisibility Visibility { get; set; } = MethodVisibility.Private;

    public bool IsStatic { get; set; }

    public bool IsAbstract { get; set; }

    public bool IsVirtual { get; set; }

    public bool IsOverride { get; set; }

    public bool IsAsync { get; set; }

    public bool IsConstructor { get; set; }

    public List<MethodParameter> Parameters { get; set; } = new();

    public CSharpLocationInfo? Location { get; set; }

    public MethodComplexityMetrics Metrics { get; set; } = new();

    public Dictionary<string, object> Metadata { get; set; } = new();
}

/// <summary>
/// Visibility levels for methods
/// </summary>
public enum MethodVisibility
{
    Private,
    Protected,
    Internal,
    Public,
    ProtectedInternal,
    PrivateProtected
}

/// <summary>
/// Represents a method parameter
/// </summary>
public class MethodParameter
{
    public string Name { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;

    public bool HasDefaultValue { get; set; }

    /// <summary>
    /// Default value if any
    /// </summary>
    public string? DefaultValue { get; set; }

    public bool IsRef { get; set; }

    public bool IsOut { get; set; }

    public bool IsParams { get; set; }
}

/// <summary>
/// Complexity metrics for a method
/// </summary>
public class MethodComplexityMetrics
{
    public int LineCount { get; set; }

    public int ParameterCount { get; set; }

    public int LocalVariableCount { get; set; }

    /// <summary>
    /// Number of method calls made by this method
    /// </summary>
    public int MethodCallCount { get; set; }

    /// <summary>
    /// Number of field/property accesses
    /// </summary>
    public int FieldAccessCount { get; set; }

    public bool HasExceptionHandling { get; set; }

    public int CognitiveComplexity { get; set; }
}