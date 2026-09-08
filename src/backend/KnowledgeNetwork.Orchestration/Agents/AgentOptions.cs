namespace KnowledgeNetwork.Orchestration.Agents;

/// <summary>
/// How the agent is launched. Bound from the "Agent" configuration section.
/// </summary>
/// <remarks>
/// <b>Every value here is stated rather than inherited, and that is the point.</b> A launched
/// agent otherwise picks up the host machine's own configuration — model, effort, output style,
/// plugins, skills. On the machine the streaming spike ran on that meant 77 tools and 57 skills
/// loaded into runs needing neither. A run is only reproducible if the runner says what it wants.
/// </remarks>
public sealed class AgentOptions
{
    public const string SectionName = "Agent";

    /// <summary>
    /// Which model to run. Sonnet by default, and measured rather than assumed: against Opus on
    /// an identical task it finished slightly faster, streamed just as legibly, and metered at
    /// under half the price.
    /// </summary>
    public string Model { get; set; } = "sonnet";

    /// <summary>How hard the model works before answering.</summary>
    public string Effort { get; set; } = "xhigh";

    /// <summary>
    /// How long one agent step may take before its process tree is killed.
    /// </summary>
    /// <remarks>
    /// A limit exists only so a wedged run eventually fails instead of holding a working copy
    /// open forever. It is deliberately generous: killing an agent that was working fine is a
    /// worse outcome than waiting.
    /// </remarks>
    public int StepTimeoutMinutes { get; set; } = 30;

    /// <summary>
    /// Whether to ask for token-by-token output.
    /// </summary>
    /// <remarks>
    /// Off by default. Partial messages exist to stop a live view going silent for several
    /// seconds while the agent writes its closing answer — a real problem for a screen somebody
    /// is watching, and no problem at all for a run being recorded into commits. Nothing reads
    /// them yet, and they multiply the number of lines by a large factor, so the screen that
    /// wants them turns them on.
    /// </remarks>
    public bool IncludePartialMessages { get; set; }

    public TimeSpan StepTimeout => TimeSpan.FromMinutes(StepTimeoutMinutes);
}
