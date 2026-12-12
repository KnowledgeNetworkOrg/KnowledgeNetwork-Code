using KnowledgeNetworkCode.Orchestration.Agents;

namespace KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

public sealed record ChatMessage(
    int Number,
    ChatSpeaker Speaker,
    string Text,
    DateTimeOffset SaidAt,
    ChatReplyState? ReplyState,
    DateTimeOffset? EndedAt,
    AgentUsage? Usage,
    decimal? SizeInDollars,
    IReadOnlyList<ChatCommandUse> Commands);
