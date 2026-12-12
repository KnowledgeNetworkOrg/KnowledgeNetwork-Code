using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

namespace KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;

/// <summary>
/// The chats this computer holds, one text file each in one folder, added to and never rewritten.
/// </summary>
/// <remarks>
/// There is no member that removes a chat: the person manages the folder, and the tool never
/// removes one.
/// </remarks>
public interface IChatStore
{
    /// <summary>Starts a new chat at the place, setting the place's current chat aside.</summary>
    StoredChat Start(ChatPlace place, string agent, string model);

    /// <summary>The place's current chat, whole, or null when it has none.</summary>
    StoredChat? FindCurrent(ChatPlace place);

    /// <summary>One chat, current or set aside, or null when there is no such chat.</summary>
    StoredChat? Read(string chatId);

    /// <summary>Every chat, or one place's, most recently used first.</summary>
    IReadOnlyList<ChatListing> List(ChatPlace? place = null);

    /// <summary>Adds the person's words whole, or null when there is no such chat.</summary>
    ChatMessage? AddPersonMessage(string chatId, string text);

    /// <summary>Begins a reply, held open in memory until it ends, or null when there is no such chat.</summary>
    ChatMessage? BeginReply(string chatId);

    /// <summary>Ends a reply this store holds open, or false when there is no such chat or message.</summary>
    bool EndReply(string chatId, int number, ChatReplyEnding ending);

    /// <summary>Sets or clears the agent's name for the session.</summary>
    bool SetSession(string chatId, string? sessionName);

    /// <summary>Sets the place's current chat aside; an already set-aside chat is left as it is.</summary>
    bool SetAside(string chatId);

    /// <summary>Makes a set-aside chat current again, where the place keeps sessions.</summary>
    bool MakeCurrent(string chatId);
}
