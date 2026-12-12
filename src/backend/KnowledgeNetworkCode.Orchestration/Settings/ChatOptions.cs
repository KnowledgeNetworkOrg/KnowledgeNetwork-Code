namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>
/// The one agent and model a new chat uses, bound from the "Chat" configuration section.
/// </summary>
/// <remarks>
/// Every new chat takes this default and keeps it for its life. Unset means a new chat cannot
/// start; the engine refuses an agent or model it cannot use, and the reply says why.
/// </remarks>
public sealed class ChatOptions
{
    public const string SectionName = "Chat";

    public string? Agent { get; set; }

    public string? Model { get; set; }
}
