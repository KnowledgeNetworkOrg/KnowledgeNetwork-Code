using KnowledgeNetwork.Domains.Code.Models.Common;

namespace KnowledgeNetwork.Domains.Code.Models.Files;

/// <summary>
/// Represents a dependency relationship created by using directives
/// </summary>
public class UsingDependencyEdge
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// ID of the file that contains the using directive (source)
    /// </summary>
    public string SourceFileId { get; set; } = string.Empty;

    /// <summary>
    /// ID of the file that provides the namespace being used (target)
    /// </summary>
    public string TargetFileId { get; set; } = string.Empty;

    /// <summary>
    /// The namespace being imported
    /// </summary>
    public string NamespaceName { get; set; } = string.Empty;

    /// <summary>
    /// The exact using directive text
    /// </summary>
    public string UsingDirective { get; set; } = string.Empty;

    public UsingDirectiveType DirectiveType { get; set; } = UsingDirectiveType.Namespace;

    public bool IsGlobal { get; set; }

    public bool IsStatic { get; set; }

    public bool IsAlias { get; set; }

    /// <summary>
    /// Alias name if this is an alias directive
    /// </summary>
    public string? AliasName { get; set; }

    public bool IsExternalAssembly { get; set; }

    /// <summary>
    /// Name of the external assembly if applicable
    /// </summary>
    public string ExternalAssemblyName { get; set; } = string.Empty;

    /// <summary>
    /// Whether this using is actually utilized in the source file
    /// </summary>
    public bool IsUtilized { get; set; }

    /// <summary>
    /// Number of times types from this namespace are used
    /// </summary>
    public int UtilizationCount { get; set; }

    /// <summary>
    /// Specific types from this namespace that are used
    /// </summary>
    public List<string> UtilizedTypes { get; set; } = new();

    public CSharpLocationInfo? UsingLocation { get; set; }

    public Dictionary<string, object> Metadata { get; set; } = new();
}

/// <summary>
/// Types of using directives
/// </summary>
public enum UsingDirectiveType
{
    /// <summary>
    /// Regular namespace using (using System;)
    /// </summary>
    Namespace,

    /// <summary>
    /// Static using (using static System.Math;)
    /// </summary>
    Static,

    /// <summary>
    /// Alias using (using Dict = System.Collections.Generic.Dictionary;)
    /// </summary>
    Alias,

    /// <summary>
    /// Global using (global using System;)
    /// </summary>
    Global,

    /// <summary>
    /// Global static using (global using static System.Math;)
    /// </summary>
    GlobalStatic,

    /// <summary>
    /// Global alias using (global using Dict = System.Collections.Generic.Dictionary;)
    /// </summary>
    GlobalAlias
}