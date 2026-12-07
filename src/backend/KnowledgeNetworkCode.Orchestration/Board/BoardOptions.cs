namespace KnowledgeNetworkCode.Orchestration.Board;

/// <summary>
/// One GitHub project board: its owner and number. Each entry of the "Boards" setting holds one,
/// and an old settings file's single "Board" section is read as a list of one.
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

    /// <summary>
    /// Whether this is the same board as the one named: the same project number under the same
    /// owner, compared trimmed and ignoring case as GitHub matches logins.
    /// </summary>
    public bool IsSameBoard(string owner, int projectNumber) =>
        ProjectNumber == projectNumber
        && string.Equals(Owner?.Trim(), owner?.Trim(), StringComparison.OrdinalIgnoreCase);
}
