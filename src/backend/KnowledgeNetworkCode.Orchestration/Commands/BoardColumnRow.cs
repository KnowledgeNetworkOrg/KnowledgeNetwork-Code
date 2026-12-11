namespace KnowledgeNetworkCode.Orchestration.Commands;

/// <summary>One column of a board: its count always, and its cards only when it plays a role.</summary>
public sealed record BoardColumnRow
{
    public required string Name { get; init; }

    /// <summary>Null when the column plays none of the three roles an AI is given rows for.</summary>
    public ColumnRole? Role { get; init; }

    /// <summary>Every card in the column, whether or not its rows are given.</summary>
    public required int Count { get; init; }

    /// <summary>Every card when <see cref="Role"/> is set, empty otherwise.</summary>
    public required IReadOnlyList<BoardCardRow> Cards { get; init; }
}
