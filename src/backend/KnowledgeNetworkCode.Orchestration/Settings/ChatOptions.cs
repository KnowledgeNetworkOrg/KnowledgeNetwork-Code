namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>
/// The one agent, model and effort level chats use, bound from the "Chat" configuration section.
/// </summary>
/// <remarks>
/// Every new chat takes this default and keeps the agent and model for its life. The effort
/// level is read at each message, so a change applies from the next one. An unset agent or model
/// means a new chat cannot start; the engine refuses an agent or model it cannot use, and the
/// reply says why.
/// </remarks>
public sealed class ChatOptions
{
    public const string SectionName = "Chat";

    public string? Agent { get; set; }

    public string? Model { get; set; }

    /// <summary>The level a message to a Claude Code chat is sent with; unset sends none.</summary>
    public string? Effort { get; set; }
}
