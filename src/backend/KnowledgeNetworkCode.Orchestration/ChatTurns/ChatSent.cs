namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>A message taken: which chat, and the numbers of the person's message and its reply.</summary>
public sealed record ChatSent(string ChatId, int PersonMessage, int Reply);
