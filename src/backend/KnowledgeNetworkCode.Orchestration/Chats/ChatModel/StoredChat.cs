namespace KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

public sealed record StoredChat(
    string Id,
    ChatPlace Place,
    string Agent,
    string Model,
    string? SessionName,
    DateTimeOffset StartedAt,
    DateTimeOffset LastUsedAt,
    DateTimeOffset? SetAsideAt,
    IReadOnlyList<ChatMessage> Messages)
{
    public bool IsCurrent => SetAsideAt is null;
}
