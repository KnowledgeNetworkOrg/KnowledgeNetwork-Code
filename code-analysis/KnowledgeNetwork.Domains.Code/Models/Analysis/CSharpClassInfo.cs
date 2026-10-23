namespace KnowledgeNetwork.Domains.Code.Models.Analysis;

/// <summary>
/// Information about a class declaration
/// </summary>
public class CSharpClassInfo
{
    public string Name { get; set; } = string.Empty;

    public string Namespace { get; set; } = string.Empty;

    /// <summary>
    /// Access modifiers and other modifiers
    /// </summary>
    public string Modifiers { get; set; } = string.Empty;

    public int LineNumber { get; set; }
}