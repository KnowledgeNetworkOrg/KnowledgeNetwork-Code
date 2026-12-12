using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>Either a new chat started or why it was not.</summary>
public sealed record ChatStartResult(StoredChat? Chat, ChatRefusal? Refused);
