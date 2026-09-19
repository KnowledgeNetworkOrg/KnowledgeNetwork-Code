namespace KnowledgeNetwork.Orchestration.Agents;

/// <summary>
/// How the agent is launched. Bound from the "Agent" configuration section.
/// </summary>
/// <remarks>
/// <b>Every value here is stated rather than inherited, and that is the point.</b> A launched
/// agent otherwise picks up the host machine's own configuration — model, effort, output style,
/// plugins, skills. On the machine the streaming spike ran on that meant 77 tools and 57 skills
/// loaded into runs needing neither. A run is only reproducible if the harness says what it wants.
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
    /// How long one agent step may take before its process tree is killed. 0, the default, means
    /// no limit.
    /// </summary>
    /// <remarks>
    /// There was a 30-minute limit until 2026-09-16, and the owner removed it: a limit cannot tell
    /// a wedged agent from one doing a long piece of honest work, and killing the second is worse
    /// than waiting. What replaces it is still only a goal — once a step has run longer than some
    /// time, something looks at it and judges whether it is stuck — and nothing does that yet. A
    /// person can still cancel a run by hand, and a positive number here brings a hard limit back.
    /// </remarks>
    public int StepTimeoutMinutes { get; set; }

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

    /// <summary>The limit as a span, or null when there is none.</summary>
    public TimeSpan? StepTimeout => StepTimeoutMinutes > 0 ? TimeSpan.FromMinutes(StepTimeoutMinutes) : null;
}
