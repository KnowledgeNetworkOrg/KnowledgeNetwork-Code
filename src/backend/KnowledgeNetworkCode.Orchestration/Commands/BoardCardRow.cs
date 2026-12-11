namespace KnowledgeNetworkCode.Orchestration.Commands;

/// <summary>One card as an AI reads it: what it is called and where it lives, not what it says.</summary>
public sealed record BoardCardRow
{
    /// <summary>Null for a draft item, which exists only on the board.</summary>
    public int? Number { get; init; }

    public required string Title { get; init; }

    /// <summary>The labels' names only, because a colour means nothing to a reader.</summary>
    public required IReadOnlyList<string> Labels { get; init; }

    /// <summary>Null for a draft item.</summary>
    public string? Repository { get; init; }
}
