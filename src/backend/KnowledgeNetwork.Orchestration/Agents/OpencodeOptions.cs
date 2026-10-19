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
    /// <remarks>
    /// An OpenCode Go model, so the default needs that plan. A person without the plan sets
    /// <c>Opencode:Model</c> to one that <c>opencode models</c> lists.
    /// </remarks>
    public string Model { get; set; } = "opencode-go/deepseek-v4.1-flash";

    /// <summary>
    /// The model variant — opencode's word for how hard the model works, as <c>high</c>, <c>max</c>
    /// or <c>minimal</c>, and which ones exist depends on the provider. Empty, the default, passes
    /// none, so the provider's own default applies and no effort is recorded for the step.
    /// </summary>
    /// <remarks>
    /// Left empty by default rather than set to something like Claude Code's <c>xhigh</c>: the names
    /// are provider-specific, and a name the provider does not know would fail every opencode step.
    /// </remarks>
    public string Variant { get; set; } = "";

    /// <summary>
    /// The configuration home opencode runs under, as <c>XDG_CONFIG_HOME</c>. Empty means a folder
    /// of this tool's own under the platform's local application data folder.
    /// </summary>
    /// <remarks>
    /// What the home keeps out, and what is copied in, is <see cref="OpencodeConfig"/>'s to say.
    /// </remarks>
    public string HomeFolder { get; set; } = "";

    /// <summary>The configuration home as an absolute path, with the default filled in.</summary>
    public string ResolveHome()
    {
        if (!string.IsNullOrWhiteSpace(HomeFolder))
        {
            return Path.GetFullPath(HomeFolder);
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        // Not every platform has that folder configured; a temp folder is a poor home but a
        // working one, and is better than failing to start.
        var baseFolder = string.IsNullOrWhiteSpace(appData) ? Path.GetTempPath() : appData;

        return Path.Combine(baseFolder, "KnowledgeNetwork-Code", "opencode-home");
    }

    /// <summary>
    /// How long one agent step may take before its process tree is killed. 0, the default, means
    /// no limit — the same rule as <see cref="AgentOptions"/>.
    /// </summary>
    public int StepTimeoutMinutes { get; set; }

    public TimeSpan? StepTimeout => StepTimeoutMinutes > 0 ? TimeSpan.FromMinutes(StepTimeoutMinutes) : null;
}
