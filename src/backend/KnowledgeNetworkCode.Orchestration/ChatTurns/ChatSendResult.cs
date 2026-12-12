namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>Either a message taken or why it was not.</summary>
public sealed record ChatSendResult(ChatSent? Sent, ChatRefusal? Refused);
