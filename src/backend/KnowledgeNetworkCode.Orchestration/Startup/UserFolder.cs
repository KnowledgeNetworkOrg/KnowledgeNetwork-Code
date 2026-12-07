using Microsoft.Extensions.Configuration;

namespace KnowledgeNetworkCode.Orchestration.Startup;

/// <summary>
/// The folder that holds this person's own settings on this computer: <c>~/.kncode/</c>.
/// </summary>
/// <remarks>
/// Apart from <see cref="DataFolder"/> so that a settings file is not tied to where runs are kept,
/// and can travel with the person rather than with one copy of the tool (#358, later).
/// </remarks>
public sealed class UserFolder
{
    /// <summary>The configuration key that names another folder for a person's settings.</summary>
    /// <remarks>
    /// Read like <see cref="DataFolder.PathKey"/>: from the command line, the environment or
    /// <c>appsettings.json</c>, never from a settings file. A test or a second copy gives one so
    /// that it never writes the person's real files.
    /// </remarks>
    public const string PathKey = "UserFolder";

    private UserFolder(string path) => Path = path;

    /// <summary>The folder, as an absolute path.</summary>
    public string Path { get; }

    /// <summary>The configured folder, or <c>.kncode</c> under the person's home folder.</summary>
    public static UserFolder Resolve(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return new UserFolder(System.IO.Path.GetFullPath(configured));
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // Not every platform has that folder configured; a temp folder is a poor home but a working
        // one, and is better than failing to start.
        var baseFolder = string.IsNullOrWhiteSpace(home) ? System.IO.Path.GetTempPath() : home;

        return new UserFolder(System.IO.Path.Combine(baseFolder, ".kncode"));
    }

    /// <summary>This person's settings on this computer.</summary>
    public string SettingsFile => System.IO.Path.Combine(Path, "settings.json");

    /// <summary>The computer's name, its projects and how many runs it takes at once.</summary>
    public string ComputerFile => System.IO.Path.Combine(Path, "computer.json");
}
