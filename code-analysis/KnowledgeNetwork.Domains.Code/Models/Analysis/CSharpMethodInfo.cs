namespace KnowledgeNetwork.Domains.Code.Models.Analysis;

/// <summary>
/// Information about a method declaration
/// </summary>
public class CSharpMethodInfo
{
    public string Name { get; set; } = string.Empty;

    public string ReturnType { get; set; } = string.Empty;

    /// <summary>
    /// Access modifiers and other modifiers
    /// </summary>
    public string Modifiers { get; set; } = string.Empty;

    /// <summary>
    /// Method parameters with their types
    /// </summary>
    public List<string> Parameters { get; set; } = new();

    public int LineNumber { get; set; }

    /// <summary>
    /// Name of the class containing this method
    /// </summary>
    public string ClassName { get; set; } = string.Empty;
}