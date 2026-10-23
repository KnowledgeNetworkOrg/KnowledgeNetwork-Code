using KnowledgeNetwork.Domains.Code.Models.Common;

namespace KnowledgeNetwork.Domains.Code.Models.Classes;

/// <summary>
/// Information about an interface method implementation
/// </summary>
public class InterfaceMethodImplementation
{
    public string MethodName { get; set; } = string.Empty;

    public string MethodSignature { get; set; } = string.Empty;

    /// <summary>
    /// Name of the implementing method in the class
    /// </summary>
    public string ImplementingMethodName { get; set; } = string.Empty;

    public bool IsExplicit { get; set; }

    /// <summary>
    /// Whether the implementation is in the current class or inherited
    /// </summary>
    public bool IsInherited { get; set; }

    public CSharpLocationInfo? ImplementationLocation { get; set; }
}