using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

/// <summary>One message of a chat as an AI reads it, with no agent, model, spending or commands.</summary>
public sealed record ChatSaidMessage
{
    public required int Number { get; init; }

    public required ChatSpeaker Speaker { get; init; }

    public required DateTimeOffset At { get; init; }

    public required string Text { get; init; }

    public ChatReplyState? Reply { get; init; }

    public DateTimeOffset? EndedAt { get; init; }
}
