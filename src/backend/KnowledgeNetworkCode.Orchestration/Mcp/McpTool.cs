namespace KnowledgeNetworkCode.Orchestration.Mcp;

/// <summary>One tool an address offers, as MCP's <c>tools/list</c> describes it.</summary>
public sealed record McpTool(string Name, string Description, string Schema);
