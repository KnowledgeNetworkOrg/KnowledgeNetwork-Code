using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;

namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>One running turn's feed, as the engine writes it.</summary>
public interface IChatLiveTurn
{
    void Said(string text);

    void CommandCalled(string command, ChatCommandResult result);

    /// <summary>Ends the turn. Calling it twice does nothing.</summary>
    void End(ChatReplyOutcome outcome);
}
