namespace KnowledgeNetworkCode.Orchestration.Commands;

/// <summary>One chat in a list, with only what its place, dates and message count say.</summary>
public sealed record HeldChatRow
{
    public required string Chat { get; init; }

    public required string Kind { get; init; }

    public required string Key { get; init; }

    public string? Repository { get; init; }

    public int? Number { get; init; }

    public string? Board { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required DateTimeOffset LastUsedAt { get; init; }

    public required bool IsCurrent { get; init; }

    public required int MessageCount { get; init; }

    public string? FirstQuestion { get; init; }
}
