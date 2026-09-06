namespace KnowledgeNetwork.Orchestration.Board;

/// <summary>
/// Which GitHub project board this tool mirrors. Bound from the "Board" configuration section.
/// </summary>
public sealed class BoardOptions
{
    public const string SectionName = "Board";

    /// <summary>The GitHub login that owns the project — a user or an organisation.</summary>
    public string Owner { get; set; } = "";

    /// <summary>
    /// The project's number as it appears in its URL, not its node id. Run
    /// <c>gh project list --owner &lt;owner&gt;</c> to find it.
    /// </summary>
    public int ProjectNumber { get; set; }
}
