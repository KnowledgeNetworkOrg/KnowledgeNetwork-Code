namespace KnowledgeNetworkCode.Orchestration.Mcp;

/// <summary>What one tool call says back, and whether it refused rather than recorded.</summary>
public sealed record McpToolResult(string Text, bool Refused);
