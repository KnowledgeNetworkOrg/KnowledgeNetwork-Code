namespace KnowledgeNetwork.Orchestration.Workspaces;

/// <summary>
/// Where working copies live on disk. Bound from the "Workspaces" configuration section.
/// </summary>
public sealed class WorkspaceOptions
{
    public const string SectionName = "Workspaces";

    /// <summary>
    /// The folder everything else hangs off. Empty means the platform's local application data
    /// folder.
    /// </summary>
    /// <remarks>
    /// Deliberately outside the source tree, for the same reason a build output folder is: these
    /// are large, disposable, specific to one machine, and must never be committed by accident. A
    /// workspace under the repository would also sit inside the repository being analysed, which
    /// is a class of confusion worth never having.
    /// </remarks>
    public string Root { get; set; } = "";

    /// <summary>
    /// How long anything that touches the network — the first clone of a repository, a refresh,
    /// checking out a working copy — may take before it is abandoned.
    /// </summary>
    /// <remarks>
    /// Far longer than the default for a local git command, because a first clone of a large
    /// repository legitimately takes minutes. The point of the limit is only that a stalled
    /// download eventually fails instead of holding a run open forever.
    /// </remarks>
    public int NetworkTimeoutSeconds { get; set; } = 600;

    /// <summary>The root as an absolute path, with the default filled in.</summary>
    public string ResolveRoot()
    {
        if (!string.IsNullOrWhiteSpace(Root))
        {
            return Path.GetFullPath(Root);
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        // Not every platform has that folder configured; a temp folder is a poor home but a
        // working one, and is better than failing to start.
        var baseFolder = string.IsNullOrWhiteSpace(appData) ? Path.GetTempPath() : appData;

        return Path.Combine(baseFolder, "KnowledgeNetwork-Code", "workspaces");
    }

    public TimeSpan NetworkTimeout => TimeSpan.FromSeconds(NetworkTimeoutSeconds);
}
