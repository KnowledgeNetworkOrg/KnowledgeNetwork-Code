namespace KnowledgeNetworkCode.Orchestration.Commands;

/// <summary>One card's words and the facts beside it, as an AI reads them.</summary>
public sealed record CardText
{
    public required string Repository { get; init; }

    public required int Number { get; init; }

    public required string Title { get; init; }

    public required string State { get; init; }

    public required string Url { get; init; }

    public required IReadOnlyList<string> Labels { get; init; }

    public string? Author { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required string Body { get; init; }

    public required int CommentCount { get; init; }

    public required IReadOnlyList<CardCommentRow> Comments { get; init; }
}
