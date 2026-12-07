namespace KnowledgeNetworkCode.Orchestration.Settings;

/// <summary>
/// The branch one computer reads a project's shared file from.
/// </summary>
/// <remarks>
/// A list of these is used rather than a map because a checkout path holds <c>:</c> on Windows,
/// which cannot be a configuration key. Both strings have a public setter so configuration and a
/// request body both bind them.
/// </remarks>
public sealed class PickedBranch
{
    public string Path { get; set; } = "";

    public string Branch { get; set; } = "";
}
