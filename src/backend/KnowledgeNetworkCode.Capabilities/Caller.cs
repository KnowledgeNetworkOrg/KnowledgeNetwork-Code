namespace KnowledgeNetworkCode.Capabilities;

/// <summary>Who is calling a command: an outside AI application, or a chat's running turn.</summary>
/// <param name="ChatPlaceKind">
/// The kind of place a chat belongs to, <c>card</c> or <c>board</c>; null for an AI application.
/// </param>
public sealed record Caller(
    string Id,
    string Name,
    CallerKind Kind = CallerKind.AiApplication,
    string? ChatPlaceKind = null);
