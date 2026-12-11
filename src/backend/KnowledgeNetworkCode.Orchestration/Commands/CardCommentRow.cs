namespace KnowledgeNetworkCode.Orchestration.Commands;

/// <summary>One comment on a card, as an AI reads it: its writer, when, and its words.</summary>
public sealed record CardCommentRow
{
    public string? By { get; init; }

    public required DateTimeOffset At { get; init; }

    public required string Body { get; init; }
}
