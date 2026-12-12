namespace KnowledgeNetworkCode.Capabilities;

/// <summary>What a command is, and who it is offered to.</summary>
/// <param name="OnlyForChatsAt">
/// The kind of place, <c>card</c> or <c>board</c>, a chat must belong to for the command to be
/// offered; null offers it to every caller.
/// </param>
public sealed record CommandDescription(
    string Name,
    string Description,
    CommandGroup Group,
    IReadOnlyList<CommandInput> Inputs,
    string? OnlyForChatsAt = null)
{
    public bool IsOfferedTo(Caller caller) =>
        OnlyForChatsAt is null
        || (caller.Kind == CallerKind.Chat
            && string.Equals(caller.ChatPlaceKind, OnlyForChatsAt, StringComparison.Ordinal));
}
