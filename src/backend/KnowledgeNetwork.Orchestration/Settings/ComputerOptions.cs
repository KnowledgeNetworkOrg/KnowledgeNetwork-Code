namespace KnowledgeNetwork.Orchestration.Settings;

/// <summary>What this computer is called and which checkouts it serves.</summary>
public sealed class ComputerOptions
{
    public const string SectionName = "Computer";

    /// <summary>The computer's name, or the host name when the computer file sets none.</summary>
    public string Name { get; set; } = Environment.MachineName;

    /// <summary>The local checkouts this computer serves, each holding one project.</summary>
    /// <remarks>Starts empty and is never pre-filled: binding adds to a list that is already there.</remarks>
    public List<string> HomeRepositories { get; set; } = [];
}
