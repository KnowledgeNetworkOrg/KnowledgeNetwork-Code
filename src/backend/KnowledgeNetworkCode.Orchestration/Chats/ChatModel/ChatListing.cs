namespace KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

public sealed record ChatListing(
    string ChatId,
    ChatPlace Place,
    string Agent,
    string Model,
    DateTimeOffset StartedAt,
    DateTimeOffset LastUsedAt,
    bool IsCurrent,
    int MessageCount,
    string? FirstQuestion);
