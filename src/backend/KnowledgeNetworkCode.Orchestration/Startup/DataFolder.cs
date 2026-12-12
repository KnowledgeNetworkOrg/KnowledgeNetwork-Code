using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Configuration;

namespace KnowledgeNetworkCode.Orchestration.Startup;

/// <summary>
/// The one folder that holds everything this copy of the tool keeps on this computer: the runs
/// database, the logs, the working copies and their shared clones, opencode's configuration home,
/// the copies of each project's shared file last read from GitHub, the fingerprints of the
/// secrets an AI application calls the MCP server with, and the chats.
/// </summary>
/// <remarks>
/// Set in one place and locked as one (#538). A copy given a separate location for only some of
/// these could share the rest with another copy, and its clean-ups would then delete folders the
/// other copy's runs still use. With one folder, a mistake gives either a fully separate tool or a
/// refusal to start.
/// </remarks>
public sealed class DataFolder
{
    /// <summary>The configuration key that names another folder for everything.</summary>
    /// <remarks>
    /// Read from the command line, the environment or <c>appsettings.json</c>, never from a
    /// settings file a person edits. A folder that holds runs is not moved by it: each run names
    /// its working copy by full path (<see cref="RunFoldersElsewhere"/>).
    /// </remarks>
    public const string PathKey = "DataFolder";

    /// <summary>
    /// The settings that each moved one part of the folder before #538, and are now refused at
    /// start rather than ignored: a copy that silently ignored a moved runs database would sweep
    /// the folders of the runs that database lists.
    /// </summary>
    public static readonly IReadOnlyList<string> RetiredKeys =
        ["RunsDatabase", "SettingsFile", "Workspaces:Root", "Opencode:HomeFolder"];

    private DataFolder(string path) => Path = path;

    /// <summary>The folder, as an absolute path.</summary>
    public string Path { get; }

    /// <summary>The configured folder, or this tool's own folder under local application data.</summary>
    public static DataFolder Resolve(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return new DataFolder(System.IO.Path.GetFullPath(configured));
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        // Not every platform has that folder configured; a temp folder is a poor home but a
        // working one, and is better than failing to start.
        var baseFolder = string.IsNullOrWhiteSpace(appData) ? System.IO.Path.GetTempPath() : appData;

        return new DataFolder(System.IO.Path.Combine(baseFolder, "KnowledgeNetwork-Code"));
    }

    public string RunsDatabase => Inside("runs.db");

    /// <summary>
    /// The settings file from before settings moved to <see cref="UserFolder"/>. Read only by the
    /// one first start that moves it, and by the panel that shows its boards.
    /// </summary>
    /// <remarks>
    /// Deliberately not <c>appsettings.json</c>. That file ships with the tool and is
    /// source-controlled, so a user who edits it is fighting the next update and risks committing
    /// their own account name into somebody else's repository.
    /// </remarks>
    public string SettingsFile => Inside("settings.json");

    public string Logs => Inside("logs");

    /// <summary>The working copies, under <c>runs</c>, and the shared clones they are cut from.</summary>
    public string Workspaces => Inside("workspaces");

    /// <summary>The folder every run's working copy is cut into, one folder per run.</summary>
    public string RunsFolder => System.IO.Path.Combine(Workspaces, "runs");

    public string OpencodeHome => Inside("opencode-home");

    /// <summary>What was last read from GitHub for each project's shared file.</summary>
    public string SharedFileCopies => Inside("shared-file-copies.json");

    /// <summary>The AI applications the person has made secrets for, as their fingerprints.</summary>
    public string McpCallers => Inside("mcp-callers.json");

    /// <summary>One folder per conflict judge session, holding its copies of the run.</summary>
    public string Judge => Inside("judge");

    /// <summary>
    /// One folder per kind of place, then one text file per chat, added to and never rewritten; the
    /// person may read, move or delete them.
    /// </summary>
    public string Chats => Inside("chats");

    /// <summary>The conflict reports, one file per judge session, kept across runs.</summary>
    public string ConflictReports => Inside("conflict-reports");

    /// <summary>The one folder every chat agent runs in, empty, shared by every conversation.</summary>
    public string ChatFolder => Inside("chat");

    /// <summary>The file whose open handle is the lock on this whole folder.</summary>
    /// <remarks>
    /// The name older copies gave the lock beside the runs database, which by default sat in this
    /// folder, so an older copy and this one started on the same folder still refuse each other.
    /// </remarks>
    public string LockFile => Inside("runs.db.lock");

    /// <summary>Whether <paramref name="path"/> is this folder or inside it.</summary>
    public bool Holds(string path)
    {
        var full = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
        var folder = System.IO.Path.TrimEndingDirectorySeparator(Path);

        return full.Equals(folder, StringComparison.OrdinalIgnoreCase)
            || full.StartsWith(folder + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The stored working copies, of <paramref name="directories"/>, that are not a folder directly
    /// inside this folder's <see cref="RunsFolder"/>.
    /// </summary>
    /// <remarks>
    /// A runs database copied from another data folder names that folder's working copies, and the
    /// lock on this folder says nothing about them (#538). One missing from disk counts too: a moved
    /// folder's rows all name a place that is gone, and starting would sweep the moved copies as
    /// unowned. A path that cannot be read counts as elsewhere.
    /// </remarks>
    public IReadOnlyList<string> RunFoldersElsewhere(IEnumerable<string> directories) =>
        directories.Where(directory => !IsRunFolder(directory)).ToList();

    /// <summary>The sentence a start that found working copies elsewhere prints before it stops.</summary>
    public string RunFoldersElsewhereRefusal(IReadOnlyList<string> elsewhere) =>
        $"The runs database in {Path} names {(elsewhere.Count == 1 ? "a working copy" : $"{elsewhere.Count} working copies")} "
        + $"outside {RunsFolder}, such as {elsewhere[0]}. That happens when a data folder is copied or moved, or "
        + "named by another path than before, or when the old Workspaces:Root setting put working copies "
        + "elsewhere: each run names its working copy by "
        + "full path, so this copy would change and delete working copies it does not hold. Start it on the folder "
        + "those working copies belong to, or start with none by moving runs.db, its runs.db-wal and runs.db-shm "
        + $"if they are there, and {RunsFolder} aside together: a start deletes every working copy no run names. "
        + "The tool did not start.";

    /// <summary>The retired settings <paramref name="configuration"/> still gives a value.</summary>
    public static IReadOnlyList<string> RetiredKeysSetIn(IConfiguration configuration) =>
        RetiredKeys.Where(key => !string.IsNullOrWhiteSpace(configuration[key])).ToList();

    /// <summary>The sentence a start that found retired settings prints before it stops.</summary>
    public string RetiredKeysRefusal(IReadOnlyList<string> keys) =>
        $"{(keys.Count == 1 ? "This setting is" : "These settings are")} no longer read: "
        + $"{string.Join(", ", keys)}. Everything this tool keeps is in one data folder, now {Path}, "
        + $"so that no copy can share half of another's. Remove {(keys.Count == 1 ? "it" : "them")} "
        + $"from the command line, the environment or appsettings.json, or set {PathKey} to keep "
        + "everything in another folder, which starts empty. The tool did not start.";

    private bool IsRunFolder(string directory) => new WorkspaceOptions { Root = Workspaces }.IsRunFolder(directory);

    private string Inside(string name) => System.IO.Path.Combine(Path, name);
}
