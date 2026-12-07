using KnowledgeNetworkCode.Orchestration.GitHub;

namespace KnowledgeNetworkCode.Orchestration.Board;

/// <summary>
/// Where a person dropped a card: the column by name, and the card it lands after, each null as
/// <see cref="IBoardStatusWriter.MoveAsync(string, string?, string?, CancellationToken, string?)"/> reads it.
/// </summary>
public sealed record MoveCardRequest
{
    public string? Status { get; init; }

    public string? After { get; init; }
}
