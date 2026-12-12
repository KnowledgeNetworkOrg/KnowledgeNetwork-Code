namespace KnowledgeNetworkCode.Orchestration.Mcp;

/// <summary>One command a chat's turn called, as the MCP server answered it.</summary>
/// <param name="Refused">True when the server's logged outcome was anything but answered.</param>
public sealed record McpCallMade(string Command, bool Refused);
