namespace KnowledgeNetworkCode.Orchestration.Mcp;

/// <summary>One outside AI application the person made a secret for.</summary>
public sealed record McpCaller(string Id, string Name, string Fingerprint, DateTimeOffset MadeAt);
