namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>
/// How this machine is shared between runs. Bound from the "Runs" configuration section.
/// </summary>
public sealed class RunOptions
{
    public const string SectionName = "Runs";

    /// <summary>
    /// How many runs may have work under way at once; the rest wait to start, in the order they were
    /// asked for. A value below 1 is read as 1 by <see cref="RunCoordinator"/>.
    /// </summary>
    public int RunsAtOnce { get; set; } = 5;
}
