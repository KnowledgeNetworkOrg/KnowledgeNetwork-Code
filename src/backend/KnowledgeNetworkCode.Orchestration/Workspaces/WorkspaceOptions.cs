using KnowledgeNetworkCode.Orchestration.Startup;

namespace KnowledgeNetworkCode.Orchestration.Workspaces;

/// <summary>
/// Where working copies live on disk. Bound from the "Workspaces" configuration section.
/// </summary>
public sealed class WorkspaceOptions
{
    public const string SectionName = "Workspaces";

    /// <summary>
    /// The folder everything else hangs off: the data folder's <c>workspaces</c>, set at start. A
    /// test sets it directly. Empty means the default data folder's.
    /// </summary>
    /// <remarks>
    /// Deliberately outside the source tree, for the same reason a build output folder is: these
    /// are large, disposable, specific to one machine, and must never be committed by accident. A
    /// workspace under the repository would also sit inside the repository being analysed, which
    /// is a class of confusion worth never having.
    /// <para>
    /// Not a setting of its own: <c>Workspaces:Root</c> is refused at start (<see cref="DataFolder.RetiredKeys"/>).
    /// </para>
    /// </remarks>
    public string Root { get; set; } = "";

    /// <summary>
    /// How long anything that touches the network may take before it is abandoned: the first clone
    /// of a repository, a refresh, setting the remote's default branch, checking out and removing a
    /// working copy, pushing a run's branch, and fetching main before a merge check.
    /// </summary>
    /// <remarks>
    /// Far longer than the default for a local git command, because a first clone of a large
    /// repository legitimately takes minutes. The point of the limit is only that a stalled
    /// download eventually fails instead of holding a run open forever. A push of a run's own
    /// commits is normally quick, so the limit matters only when the network stalls.
    /// </remarks>
    public int NetworkTimeoutSeconds { get; set; } = 600;

    /// <summary>
    /// How long a run may wait for another run to finish with a repository's shared clone before
    /// giving up, in minutes. A value below 1 is read as the default, 20.
    /// </summary>
    /// <remarks>
    /// The wait is behind another run rather than a network, so it can outlast any single git
    /// command; the limit exists only so a stuck run cannot hold every later run on that
    /// repository for ever.
    /// </remarks>
    public int GateWaitMinutes { get; set; } = DefaultGateWaitMinutes;

    private const int DefaultGateWaitMinutes = 20;

    /// <summary>The root as an absolute path, with the default filled in.</summary>
    public string ResolveRoot() =>
        string.IsNullOrWhiteSpace(Root) ? DataFolder.Resolve(null).Workspaces : Path.GetFullPath(Root);

    /// <summary>The folder every working copy is cut into, one folder per run.</summary>
    public string ResolveRunsFolder() => Path.Combine(ResolveRoot(), "runs");

    /// <summary>
    /// Whether <paramref name="directory"/> is one of the folders directly inside the runs folder,
    /// which is where the tool puts every working copy it makes. A path that cannot be read is not.
    /// </summary>
    public bool IsRunFolder(string directory)
    {
        string parent;

        try
        {
            parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory))) ?? "";
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        return string.Equals(
            Path.TrimEndingDirectorySeparator(parent),
            Path.TrimEndingDirectorySeparator(ResolveRunsFolder()),
            StringComparison.OrdinalIgnoreCase);
    }

    public TimeSpan NetworkTimeout => TimeSpan.FromSeconds(NetworkTimeoutSeconds);

    internal int ResolvedGateWaitMinutes =>
        GateWaitMinutes < 1 ? DefaultGateWaitMinutes : GateWaitMinutes;
}
