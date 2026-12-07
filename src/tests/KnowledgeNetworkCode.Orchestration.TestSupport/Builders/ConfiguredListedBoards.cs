using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Builders;

/// <summary>
/// The projects and boards as the tool reads them: a shipped file holding only <c>Board</c>, the
/// user file, then the computer file, all bound through <c>AddOrchestration</c>.
/// </summary>
/// <remarks>
/// Files rather than streams, because a reload runs every source again and a stream source refuses
/// to be read twice. The folder the tool's own clone is looked for from is a temp folder, so the
/// checkout this test runs from never becomes a project by accident.
/// </remarks>
internal sealed class ConfiguredListedBoards : IDisposable
{
    private const string Shipped = """{ "Board": { "Owner": "shipped", "ProjectNumber": 5 } }""";

    private readonly TempFolder folder = new();
    private readonly DataFolder data;
    private readonly ServiceProvider provider;
    private readonly string userFile;
    private readonly string computerFile;

    /// <param name="settingsJson">The user file, or null for a fresh install with none.</param>
    /// <param name="computerJson">The computer file, or null when it does not exist.</param>
    public ConfiguredListedBoards(string? settingsJson, string? computerJson = null)
    {
        data = DataFolder.Resolve(Path.Combine(folder.Path, "data"));
        var user = UserFolder.Resolve(Path.Combine(folder.Path, "user"));
        var shippedFile = Path.Combine(folder.Path, "shipped.json");

        Directory.CreateDirectory(user.Path);

        userFile = user.SettingsFile;
        computerFile = user.ComputerFile;
        File.WriteAllText(shippedFile, Shipped);

        if (settingsJson is not null)
        {
            File.WriteAllText(userFile, settingsJson);
        }

        if (computerJson is not null)
        {
            File.WriteAllText(computerFile, computerJson);
        }

        var sources = new ConfigurationBuilder()
            .AddJsonFile(shippedFile, optional: false, reloadOnChange: false)
            .Build();

        var shippedBoard = sources.GetSection(BoardOptions.SectionName).Get<BoardOptions>()
            ?? new BoardOptions();

        Configuration = new ConfigurationBuilder()
            .AddJsonFile(shippedFile, optional: false, reloadOnChange: false)
            .AddJsonFile(userFile, optional: true, reloadOnChange: false)
            .AddJsonFile(computerFile, optional: true, reloadOnChange: false)
            .Build();

        provider = new ServiceCollection()
            .AddLogging()
            .AddOrchestration(
                Configuration,
                data,
                user,
                shippedBoard,
                Path.Combine(folder.Path, "tool"))
            .BuildServiceProvider();

        Boards = provider.GetRequiredService<ListedBoards>();
        Projects = provider.GetRequiredService<ListedProjects>();
    }

    public IConfigurationRoot Configuration { get; }

    public ListedBoards Boards { get; }

    public ListedProjects Projects { get; }

    /// <summary>Anything else registered by <c>AddOrchestration</c>, to check what a file did.</summary>
    public T Get<T>()
        where T : notnull => provider.GetRequiredService<T>();

    /// <summary>Writes the user file again and reloads the configuration, as saving does.</summary>
    public void Rewrite(string settingsJson)
    {
        File.WriteAllText(userFile, settingsJson);
        Configuration.Reload();
    }

    public void Dispose()
    {
        provider.Dispose();

        // AddOrchestration opens the runs database in the data folder, and the SQLite pool keeps
        // that file open after the store is gone, so Windows would refuse to delete the folder.
        // Only this file's pool: emptying every pool breaks another test mid-query.
        using (var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(data.RunsDatabase) }.ToString()))
        {
            SqliteConnection.ClearPool(connection);
        }

        folder.Dispose();
    }
}
