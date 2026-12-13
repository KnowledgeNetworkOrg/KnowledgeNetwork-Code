using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>
/// Runs a chat's turn in the backend, so it outlives the page that asked for it.
/// </summary>
/// <remarks>
/// Reads (<c>FindCurrent</c>, <c>Read</c> and <c>List</c>) are not here: the caller asks
/// <c>IChatStore</c> for those. No member takes a cancellation token, because a turn belongs to
/// the backend and a page that goes away cannot stop it.
/// </remarks>
public interface IChatCoordinator
{
    /// <summary>The agent and model a new chat would use, or why none can start.</summary>
    ChatSetup Setup();

    /// <summary>
    /// The level the next message would carry as the settings stand now, trimmed, or null when
    /// none. It says nothing about which agent can use it.
    /// </summary>
    string? CurrentEffort();

    /// <summary>Why a message cannot be sent now, or null when it can.</summary>
    ChatRefusal? CannotSendNow();

    /// <summary>Stores the person's message and starts a turn to answer it.</summary>
    ChatSendResult Send(ChatPlace place, string? message, string? title);

    /// <summary>Starts a new chat at the place, setting the place's current chat aside.</summary>
    ChatStartResult StartFresh(ChatPlace place);

    /// <summary>Stops the chat's running reply, if it has one.</summary>
    ChatActionResult Stop(string chatId);

    /// <summary>Makes a set-aside board chat the place's current chat again.</summary>
    ChatActionResult MakeCurrent(string chatId);
}
