namespace KnowledgeNetworkCode.Orchestration.Board;

/// <summary>
/// The card a close, reopen or archive is for.
/// </summary>
/// <remarks>
/// Requires a JSON body because a browser asks before sending JSON to another origin, and only the
/// tool's own pages are allowed. A POST with no body is sent from any website without asking, and a
/// public project's item ids are readable by anyone. Guarding the whole API is #310.
/// </remarks>
public sealed record BoardItemRequest
{
    // Nullable so that a missing id reaches the controller's own sentence rather than MVC's
    // implicit Required check.
    public string? ItemId { get; init; }
}
