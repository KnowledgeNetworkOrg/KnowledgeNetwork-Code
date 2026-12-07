namespace KnowledgeNetworkCode.Orchestration.Mcp;

/// <summary>A caller just made, with the one copy of its secret the tool ever holds.</summary>
public sealed record MadeMcpCaller(McpCaller Caller, string Secret);
