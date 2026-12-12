namespace KnowledgeNetworkCode.Orchestration.Commands;

/// <summary>One chat's header and the page of its messages an answer holds.</summary>
public sealed record ChatSaid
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

    public required int From { get; init; }

    public int? Next { get; init; }

    public required IReadOnlyList<ChatSaidMessage> Messages { get; init; }
}
