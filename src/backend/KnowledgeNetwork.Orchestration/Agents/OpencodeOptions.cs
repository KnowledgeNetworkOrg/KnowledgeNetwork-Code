namespace KnowledgeNetwork.Orchestration.Agents;

/// <summary>
/// How opencode is launched, bound from the "Opencode" configuration section. Kept apart from
/// <see cref="AgentOptions"/> because the two agents name their models differently and opencode
/// carries its own deny rules in an agent definition rather than in flags.
/// </summary>
public sealed class OpencodeOptions
{
    public const string SectionName = "Opencode";

    /// <summary>
    /// The program to start: a name looked up on PATH, or a full path. See
    /// <see cref="OpencodeExecutable"/> for how a bare name is found on Windows.
    /// </summary>
    public string Executable { get; set; } = "opencode";

    /// <summary>
    /// The agent opencode loads, whose permission rules enforce this project's central rule: git,
    /// the GitHub CLI and docker are denied, and nothing may stop to ask a person.
    /// </summary>
    public string AgentName { get; set; } = "knowledge-network";

    /// <summary>Which model to run, as provider/model.</summary>
    public string Model { get; set; } = "opencode/deepseek-v4-flash-vision-exp";

    /// <summary>
    /// How long one agent step may take before its process tree is killed. 0, the default, means
    /// no limit — the same rule as <see cref="AgentOptions"/>, which a limit cannot tell a wedged
    /// agent from one doing a long piece of honest work.
    /// </summary>
    public int StepTimeoutMinutes { get; set; }

    public TimeSpan? StepTimeout => StepTimeoutMinutes > 0 ? TimeSpan.FromMinutes(StepTimeoutMinutes) : null;
}
