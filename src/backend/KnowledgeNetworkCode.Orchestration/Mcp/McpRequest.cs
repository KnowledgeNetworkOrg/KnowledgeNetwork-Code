namespace KnowledgeNetworkCode.Orchestration.Mcp;

/// <summary>
/// One request's body and the headers a 2026 request carries beside it, each null when the header
/// was absent.
/// </summary>
public sealed record McpRequest(
    string Body,
    string? ProtocolVersion = null,
    string? Method = null,
    string? Name = null);
