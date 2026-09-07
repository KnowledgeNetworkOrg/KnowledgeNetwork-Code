using KnowledgeNetwork.Orchestration.Board;

namespace KnowledgeNetwork.Orchestration.Settings;

/// <summary>
/// What each moment in a run means on <em>this user's</em> board.
/// </summary>
/// <remarks>
/// The tool knows a fixed handful of moments. Which column each one corresponds to is not
/// something code can know: "In review" is a column on the board this tool was built against and
/// on nobody else's necessarily. So the moments are ours and the column names are theirs, and
/// this is the join between them.
/// <para>
/// <b>Null or empty means write nothing.</b> That is the default for every moment, so a freshly
/// installed tool changes nobody's board until somebody asks it to. It is also the correct
/// setting for a board that simply has no equivalent column.
/// </para>
/// </remarks>
public sealed class StatusMappingOptions
{
    public const string SectionName = "StatusMapping";

    /// <summary>Where a card should go when a run starts against it.</summary>
    public string? RunStarted { get; set; }

    /// <summary>Where a card should go when a run opens a pull request for it.</summary>
    public string? PullRequestOpened { get; set; }

    /// <summary>
    /// Where a card should go when a run fails. Unset by default, deliberately: moving somebody's
    /// card backwards because a machine had a bad minute is worse than leaving it where it was.
    /// </summary>
    public string? RunFailed { get; set; }

    /// <summary>Every moment paired with the column it is mapped to, for reporting and validation.</summary>
    public IEnumerable<(string Moment, string? Status)> All()
    {
        yield return (nameof(RunStarted), RunStarted);
        yield return (nameof(PullRequestOpened), PullRequestOpened);
        yield return (nameof(RunFailed), RunFailed);
    }
}

/// <summary>
/// Everything a person can change about how this tool behaves, in the shape it is stored in.
/// </summary>
/// <remarks>
/// Serialising this produces exactly the settings file's contents, and the settings file is
/// layered over the shipped defaults as an ordinary configuration source. That is why there is no
/// second set of types here: the thing the page edits, the thing written to disk, and the thing
/// the rest of the application binds its options from are all the same shape.
/// </remarks>
public sealed class ToolSettings
{
    public BoardOptions Board { get; set; } = new();

    public StatusMappingOptions StatusMapping { get; set; } = new();
}

/// <summary>Where the writable settings file lives.</summary>
public static class SettingsFile
{
    /// <summary>Configuration key that overrides the location, mainly so tests need not touch a real one.</summary>
    public const string PathKey = "SettingsFile";

    /// <summary>
    /// The configured path, or the platform's local application data folder.
    /// </summary>
    /// <remarks>
    /// Deliberately not <c>appsettings.json</c>. That file ships with the tool and is
    /// source-controlled, so a user who edits it is fighting the next update and risks committing
    /// their own account name into somebody else's repository. This one belongs to the running
    /// installation, in the same place its working copies already go.
    /// </remarks>
    public static string Resolve(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var baseFolder = string.IsNullOrWhiteSpace(appData) ? Path.GetTempPath() : appData;

        return Path.Combine(baseFolder, "KnowledgeNetwork-Code", "settings.json");
    }
}
