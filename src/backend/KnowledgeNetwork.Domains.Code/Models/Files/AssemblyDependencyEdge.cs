using KnowledgeNetwork.Domains.Code.Models.Common;

namespace KnowledgeNetwork.Domains.Code.Models.Files;

/// <summary>
/// Represents a dependency on an external assembly
/// </summary>
public class AssemblyDependencyEdge
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// ID of the file that depends on the assembly (source)
    /// </summary>
    public string SourceFileId { get; set; } = string.Empty;

    public string AssemblyName { get; set; } = string.Empty;

    /// <summary>
    /// Full assembly qualified name
    /// </summary>
    public string AssemblyFullName { get; set; } = string.Empty;

    public string AssemblyVersion { get; set; } = string.Empty;

    public AssemblyDependencyType DependencyType { get; set; } = AssemblyDependencyType.Reference;

    public AssemblySource Source { get; set; } = AssemblySource.NuGet;

    /// <summary>
    /// Whether this is a direct or transitive dependency
    /// </summary>
    public bool IsDirectDependency { get; set; } = true;

    public string TargetFramework { get; set; } = string.Empty;

    public List<string> UsedNamespaces { get; set; } = new();

    public List<AssemblyTypeUsage> UsedTypes { get; set; } = new();

    /// <summary>
    /// Number of times types from this assembly are used
    /// </summary>
    public int UsageCount { get; set; } = 1;

    public DependencyImportance Importance { get; set; } = DependencyImportance.Moderate;

    /// <summary>
    /// Whether this assembly is part of the .NET Base Class Library
    /// </summary>
    public bool IsBaseClassLibrary { get; set; }

    public bool IsMicrosoftAssembly { get; set; }

    public SecurityRiskLevel SecurityRisk { get; set; } = SecurityRiskLevel.Low;

    public string License { get; set; } = string.Empty;

    /// <summary>
    /// Source location where the dependency is first introduced
    /// </summary>
    public CSharpLocationInfo? IntroductionLocation { get; set; }

    public Dictionary<string, object> Metadata { get; set; } = new();
}

/// <summary>
/// Types of assembly dependencies
/// </summary>
public enum AssemblyDependencyType
{
    /// <summary>
    /// Direct assembly reference
    /// </summary>
    Reference,

    /// <summary>
    /// Runtime dependency
    /// </summary>
    Runtime,

    /// <summary>
    /// Development/build-time dependency
    /// </summary>
    Development,

    /// <summary>
    /// Test dependency
    /// </summary>
    Test,

    /// <summary>
    /// Analyzer dependency
    /// </summary>
    Analyzer,

    /// <summary>
    /// Framework dependency
    /// </summary>
    Framework,

    /// <summary>
    /// Tool dependency
    /// </summary>
    Tool
}

/// <summary>
/// Sources where assemblies come from
/// </summary>
public enum AssemblySource
{
    /// <summary>
    /// NuGet package
    /// </summary>
    NuGet,

    /// <summary>
    /// Global Assembly Cache (GAC)
    /// </summary>
    GAC,

    /// <summary>
    /// Local file reference
    /// </summary>
    Local,

    /// <summary>
    /// .NET Framework/Runtime
    /// </summary>
    Framework,

    /// <summary>
    /// Project reference within solution
    /// </summary>
    ProjectReference,

    /// <summary>
    /// Unknown source
    /// </summary>
    Unknown
}

/// <summary>
/// Importance levels for dependencies
/// </summary>
public enum DependencyImportance
{
    /// <summary>
    /// Low importance - rarely used
    /// </summary>
    Low,

    /// <summary>
    /// Moderate importance - occasionally used
    /// </summary>
    Moderate,

    /// <summary>
    /// High importance - frequently used
    /// </summary>
    High,

    /// <summary>
    /// Critical importance - essential for application
    /// </summary>
    Critical
}

/// <summary>
/// Security risk levels for external dependencies
/// </summary>
public enum SecurityRiskLevel
{
    /// <summary>
    /// Very low risk - well-known, trusted sources
    /// </summary>
    VeryLow,

    /// <summary>
    /// Low risk - reputable sources with good track record
    /// </summary>
    Low,

    /// <summary>
    /// Moderate risk - some concerns but generally acceptable
    /// </summary>
    Moderate,

    /// <summary>
    /// High risk - significant security concerns
    /// </summary>
    High,

    /// <summary>
    /// Very high risk - known security issues or untrusted sources
    /// </summary>
    VeryHigh,

    /// <summary>
    /// Unknown risk - insufficient information to assess
    /// </summary>
    Unknown
}

/// <summary>
/// Information about how a specific type from an assembly is used
/// </summary>
public class AssemblyTypeUsage
{
    public string TypeName { get; set; } = string.Empty;

    public string FullTypeName { get; set; } = string.Empty;

    public string Namespace { get; set; } = string.Empty;

    public List<TypeUsageKind> UsageKinds { get; set; } = new();

    public int UsageCount { get; set; } = 1;

    public bool IsCritical { get; set; }

    public List<CSharpLocationInfo> UsageLocations { get; set; } = new();
}