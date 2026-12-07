namespace KnowledgeNetworkCode.Orchestration.Mcp;

/// <summary>A web server's answer to one MCP request: a status and an optional body.</summary>
public sealed record McpReply(int Status, string? Body);
