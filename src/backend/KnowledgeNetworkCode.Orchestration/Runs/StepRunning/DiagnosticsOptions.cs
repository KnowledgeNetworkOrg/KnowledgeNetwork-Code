namespace KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

/// <summary>
/// Switches the event rows #182 writes. Nothing reads it until #182 is built; the step cost rows
/// are always written (<c>RUN_STORE_DESIGN.md</c> §14).
/// </summary>
public sealed class DiagnosticsOptions
{
    public const string SectionName = "Diagnostics";

    public bool RecordRunActivity { get; set; }
}
