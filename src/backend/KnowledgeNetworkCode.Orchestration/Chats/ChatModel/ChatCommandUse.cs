namespace KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

/// <summary>A command the reply called, as the MCP server names it, and whether it was answered.</summary>
/// <remarks>Its inputs and answer are not kept.</remarks>
public sealed record ChatCommandUse(string Command, ChatCommandResult Result);
