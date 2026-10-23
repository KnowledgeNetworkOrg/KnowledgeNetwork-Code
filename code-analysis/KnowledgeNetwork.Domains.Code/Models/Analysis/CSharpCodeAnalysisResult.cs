using Microsoft.CodeAnalysis;

namespace KnowledgeNetwork.Domains.Code.Models.Analysis;

/// <summary>
/// Result of C# code analysis
/// </summary>
public class CSharpCodeAnalysisResult
{
    public bool Success { get; set; }

    public string LanguageId { get; set; } = string.Empty;

    public List<string> Errors { get; set; } = new();

    /// <summary>
    /// The parsed syntax tree (Roslyn object)
    /// </summary>
    public SyntaxTree? SyntaxTree { get; set; }

    public List<CSharpClassInfo> Classes { get; set; } = new();

    public List<CSharpMethodInfo> Methods { get; set; } = new();

    public List<CSharpPropertyInfo> Properties { get; set; } = new();

    public List<string> UsingStatements { get; set; } = new();
}