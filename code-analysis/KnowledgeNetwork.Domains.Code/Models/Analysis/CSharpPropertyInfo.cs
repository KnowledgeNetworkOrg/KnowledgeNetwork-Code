namespace KnowledgeNetwork.Domains.Code.Models.Analysis;

/// <summary>
/// Information about a property declaration
/// </summary>
public class CSharpPropertyInfo
{
    public string Name { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;

    /// <summary>
    /// Access modifiers and other modifiers
    /// </summary>
    public string Modifiers { get; set; } = string.Empty;

    public bool HasGetter { get; set; }

    public bool HasSetter { get; set; }

    public int LineNumber { get; set; }

    /// <summary>
    /// Name of the class containing this property
    /// </summary>
    public string ClassName { get; set; } = string.Empty;
}