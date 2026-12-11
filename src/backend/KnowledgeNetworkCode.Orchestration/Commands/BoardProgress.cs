namespace KnowledgeNetworkCode.Orchestration.Commands;

/// <summary>One board's progress, as an AI reads it.</summary>
public sealed record BoardProgress
{
    public required string Title { get; init; }

    public required string Owner { get; init; }

    public required int Number { get; init; }

    public required int ArchivedCount { get; init; }

    public required IReadOnlyList<BoardColumnRow> Columns { get; init; }

    /// <summary>What the reader should not assume, in fixed sentences; empty when there is nothing to say.</summary>
    public required IReadOnlyList<string> Notes { get; init; }
}
