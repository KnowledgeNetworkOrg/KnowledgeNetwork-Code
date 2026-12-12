namespace KnowledgeNetworkCode.Orchestration.Commands;

/// <summary>One answer of <c>which_chats_were_held</c>, with the page it holds and the number to
/// ask from next.</summary>
public sealed record HeldChatList
{
    public required int Total { get; init; }

    public required int Skipped { get; init; }

    public int? Next { get; init; }

    public required IReadOnlyList<HeldChatRow> Chats { get; init; }
}
