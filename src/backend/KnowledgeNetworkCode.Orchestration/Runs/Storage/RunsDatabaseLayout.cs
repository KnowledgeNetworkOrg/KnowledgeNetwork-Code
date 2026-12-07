namespace KnowledgeNetworkCode.Orchestration.Runs.Storage;

/// <summary>Why a runs database is one this version will not open.</summary>
public enum RunsDatabaseProblem
{
    /// <summary>The layout this code reads and writes, or an empty file to start afresh.</summary>
    None,

    /// <summary>An older layout: its stored words are not this code's.</summary>
    Older,

    /// <summary>A newer layout: another checkout of the tool is ahead of this one.</summary>
    Newer,

    /// <summary>Tables but no layout version: not a file this tool made.</summary>
    ForeignTables,
}

/// <summary>
/// The runs database's layout rule, in one place, so the store that refuses a file and the wipe
/// that removes it cannot disagree about which file is which.
/// </summary>
public static class RunsDatabaseLayout
{
    /// <summary>The layout this code reads and writes: <c>RUN_STORE_DESIGN.md</c> §11, §14 and §29.</summary>
    public const long Version = 12;

    /// <summary>
    /// The columns every layout of this tool's <c>Runs</c> table has carried since the first one.
    /// A table called <c>Runs</c> with all of these is this tool's; one with fewer is somebody
    /// else's, because <c>Runs</c> is a common name.
    /// </summary>
    public static readonly IReadOnlyList<string> RunsTableColumns =
        ["Id", "Repository", "CardTitle", "StartedAt", "Steps", "Branch", "Directory", "BaseCommit"];

    /// <summary>Whether a table called <c>Runs</c> with these columns is this tool's runs table.</summary>
    public static bool LooksLikeRunsTable(IEnumerable<string> columns)
    {
        var present = columns.ToHashSet(StringComparer.OrdinalIgnoreCase);

        return RunsTableColumns.All(present.Contains);
    }

    /// <summary>
    /// What a file carrying <paramref name="version"/> is to this code, given whether it holds any
    /// tables at all and whether one of them is this tool's runs table
    /// (<c>RUN_STORE_DESIGN.md</c> §6).
    /// </summary>
    /// <remarks>
    /// A layout version alone proves nothing: other programs keep their own number in the same
    /// place. A file is only called older or newer when it also carries this tool's runs table
    /// (<see cref="LooksLikeRunsTable"/>), so a wipe never reaches a database that is somebody
    /// else's.
    /// </remarks>
    public static RunsDatabaseProblem Classify(long version, bool holdsTables, bool holdsRunsTable) =>
        version == 0 ? (holdsTables ? RunsDatabaseProblem.ForeignTables : RunsDatabaseProblem.None)
        : !holdsRunsTable ? RunsDatabaseProblem.ForeignTables
        : version == Version ? RunsDatabaseProblem.None
        : version > Version ? RunsDatabaseProblem.Newer
        : RunsDatabaseProblem.Older;

    /// <summary>
    /// Every file a wipe removes, in the order it removes them: the write-ahead log and
    /// shared-memory side files SQLite keeps beside the database, then the database itself. The
    /// database goes last so a side file that will not go leaves the database in place, rather than
    /// a fresh database beside an old log. The instance lock file is deliberately not here: the open
    /// handle is the lock, not the file, so a leftover one is never stale, and the running copy
    /// holds it through the wipe so no second copy can start in between.
    /// </summary>
    public static IReadOnlyList<string> FilesToDelete(string databasePath)
    {
        var fullPath = Path.GetFullPath(databasePath);

        return [fullPath + "-wal", fullPath + "-shm", fullPath];
    }
}
