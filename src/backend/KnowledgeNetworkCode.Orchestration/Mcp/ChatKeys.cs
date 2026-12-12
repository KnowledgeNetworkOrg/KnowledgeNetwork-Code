using System.Security.Cryptography;
using KnowledgeNetworkCode.Capabilities;

namespace KnowledgeNetworkCode.Orchestration.Mcp;

/// <summary>The keys of chats' running turns, held in memory only and never written or logged.</summary>
/// <remarks>
/// The caller a key names is the chat, not the key, so an answer held for one turn is found again
/// by the chat's next turn. One open key per chat, so a chat has one turn at a time.
/// </remarks>
public sealed class ChatKeys
{
    private readonly object _gate = new();
    private readonly Dictionary<string, OpenChatKey> _open = new(StringComparer.Ordinal);

    public OpenChatKey Open(string chatId, string placeKind, Action<McpCallMade> record)
    {
        var secret = $"knc_{Hex(RandomNumberGenerator.GetBytes(32))}";
        var caller = new Caller($"chat-{chatId}", $"Chat {chatId}", CallerKind.Chat, placeKind);
        var key = new OpenChatKey(this, chatId, secret, caller, record);

        lock (_gate)
        {
            if (_open.ContainsKey(chatId))
            {
                throw new InvalidOperationException($"The chat {chatId} already has a turn running.");
            }

            _open[chatId] = key;
        }

        return key;
    }

    /// <summary>The open key this secret is, or null for a blank or unknown one.</summary>
    public OpenChatKey? Find(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return null;
        }

        lock (_gate)
        {
            return _open.Values.FirstOrDefault(key =>
                string.Equals(key.Secret, secret, StringComparison.Ordinal));
        }
    }

    internal void Dropped(string chatId, OpenChatKey key)
    {
        lock (_gate)
        {
            if (_open.TryGetValue(chatId, out var open) && ReferenceEquals(open, key))
            {
                _open.Remove(chatId);
            }
        }
    }

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
}
