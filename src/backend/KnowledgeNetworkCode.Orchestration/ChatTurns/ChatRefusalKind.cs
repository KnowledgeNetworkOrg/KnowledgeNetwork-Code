namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>Why a chat action was refused, so a caller can answer with the right status.</summary>
public enum ChatRefusalKind
{
    NoMessage,
    NoSuchChat,
    Busy,
    SetAside,
    NoAgent,
    NotReady,
    CouldNotSave,
    NotWriting,
    NotABoardChat,
}
