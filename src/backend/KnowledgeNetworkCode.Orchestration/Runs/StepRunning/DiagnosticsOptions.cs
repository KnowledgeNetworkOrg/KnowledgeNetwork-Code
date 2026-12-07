namespace KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

/// <summary>
/// Switches only the writing: the tables exist whatever this says (<c>RUN_STORE_DESIGN.md</c> §14).
/// </summary>
public sealed class DiagnosticsOptions
{
    public const string SectionName = "Diagnostics";

    public bool RecordRunActivity { get; set; }
}
