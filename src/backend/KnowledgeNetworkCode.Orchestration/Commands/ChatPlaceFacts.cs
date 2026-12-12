using System.Globalization;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

/// <summary>The words an AI needs to ask about the place a chat was held, from its key alone.</summary>
internal static class ChatPlaceFacts
{
    public static (string? Repository, int? Number, string? Board) Of(ChatPlace place)
    {
        if (string.Equals(place.Kind, ChatPlaces.CardKind, StringComparison.Ordinal))
        {
            var parts = place.Parts;

            if (parts.Count == 3
                && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                && number > 0)
            {
                return ($"{parts[0]}/{parts[1]}", number, null);
            }
        }
        else if (string.Equals(place.Kind, ChatPlaces.BoardKind, StringComparison.Ordinal))
        {
            return (null, null, place.Key);
        }

        return (null, null, null);
    }
}
