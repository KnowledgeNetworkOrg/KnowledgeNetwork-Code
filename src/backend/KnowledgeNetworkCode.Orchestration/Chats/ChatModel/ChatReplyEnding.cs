using KnowledgeNetworkCode.Orchestration.Agents;

namespace KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

/// <summary>What a caller ends a reply with.</summary>
public sealed record ChatReplyEnding
{
    public required ChatReplyOutcome Outcome { get; init; }

    public required string Text { get; init; }

    public AgentUsage? Usage { get; init; }

    public decimal? SizeInDollars { get; init; }

    public IReadOnlyList<ChatCommandUse> Commands { get; init; } = [];
}
