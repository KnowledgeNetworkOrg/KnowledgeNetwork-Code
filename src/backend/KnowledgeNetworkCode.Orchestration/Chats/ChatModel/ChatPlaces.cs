using KnowledgeNetworkCode.Orchestration.GitHub;

namespace KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

/// <summary>This tool's places. The store itself knows only a kind, a key and whether it keeps sessions.</summary>
public static class ChatPlaces
{
    public const string CardKind = "card";

    public const string BoardKind = "board";

    /// <summary>A card, named by its repository written <c>owner/name</c> and its number.</summary>
    public static ChatPlace Card(string repository, int number)
    {
        if (!RepositoryName.IsOwnerSlashName(repository) || number <= 0)
        {
            throw new ArgumentException(
                "A card place is a repository written owner/name and a number above 0.",
                nameof(repository));
        }

        return new ChatPlace(CardKind, $"{repository}/{number}", KeepsSessions: false);
    }

    /// <summary>A project board, named by its owner and the project's number.</summary>
    public static ChatPlace Board(string owner, int projectNumber)
    {
        var trimmed = owner?.Trim() ?? "";

        if (trimmed.Length == 0
            || trimmed.Any(char.IsWhiteSpace)
            || trimmed.Contains('/')
            || projectNumber <= 0)
        {
            throw new ArgumentException(
                "A board place is an owner with no whitespace or '/', and a project number above 0.",
                nameof(owner));
        }

        return new ChatPlace(BoardKind, $"{trimmed}/{projectNumber}", KeepsSessions: true);
    }
}
