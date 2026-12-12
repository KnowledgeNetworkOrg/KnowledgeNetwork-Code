namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>Either an action done or why it was not.</summary>
public sealed record ChatActionResult(ChatRefusal? Refused)
{
    /// <summary>Whether the action happened, with nothing refused.</summary>
    public bool Done => Refused is null;
}
