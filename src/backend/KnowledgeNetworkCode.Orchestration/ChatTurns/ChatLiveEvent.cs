using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>One step of a chat's reply as a page watches it being written.</summary>
/// <remarks>
/// It holds no key, session name, error text or spending, and no agent's words beyond one
/// <see cref="ChatLiveKind.Said"/> block: the page re-reads the stored reply after it ends.
/// </remarks>
public sealed record ChatLiveEvent(
    int Sequence,
    DateTimeOffset At,
    int Reply,
    ChatLiveKind Kind,
    string? Text,
    string? Command,
    ChatCommandResult? Result,
    ChatReplyOutcome? Outcome);
