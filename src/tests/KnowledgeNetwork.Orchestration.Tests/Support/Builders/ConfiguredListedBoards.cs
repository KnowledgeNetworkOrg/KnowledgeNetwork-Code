using KnowledgeNetwork.Orchestration.Settings;
using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace KnowledgeNetwork.Orchestration.Tests.Support.Builders;

/// <summary>
/// The listed boards as the tool reads them: a shipped file holding only <c>Board</c>, the person's
/// settings file layered over it, both bound through <c>AddOrchestration</c>.
/// </summary>
/// <remarks>
/// Both are files, not a stream, because a reload runs every source again and a stream source
/// refuses to be read twice.
/// </remarks>
internal sealed class ConfiguredListedBoards : IDisposable
{
    private const string Shipped = """{ "Board": { "Owner": "shipped", "ProjectNumber": 5 } }""";

    private readonly TempFolder folder = new();
    private readonly ServiceProvider provider;
    private readonly string settingsFile;

    /// <param name="settingsJson">The person's settings file, or null for a fresh install with none.</param>
    public ConfiguredListedBoards(string? settingsJson)
    {
        var data = DataFolder.Resolve(folder.Path);
        var shippedFile = Path.Combine(folder.Path, "shipped.json");

        settingsFile = data.SettingsFile;
        File.WriteAllText(shippedFile, Shipped);

        if (settingsJson is not null)
        {
            File.WriteAllText(settingsFile, settingsJson);
        }

        Configuration = new ConfigurationBuilder()
            .AddJsonFile(shippedFile, optional: false, reloadOnChange: false)
            .AddJsonFile(settingsFile, optional: true, reloadOnChange: false)
            .Build();

        provider = new ServiceCollection().AddOrchestration(Configuration, data).BuildServiceProvider();
        Boards = provider.GetRequiredService<ListedBoards>();
    }

    public IConfigurationRoot Configuration { get; }

    public ListedBoards Boards { get; }

    /// <summary>Writes the settings file again and reloads the configuration, as saving does.</summary>
    public void Rewrite(string settingsJson)
    {
        File.WriteAllText(settingsFile, settingsJson);
        Configuration.Reload();
    }

    public void Dispose()
    {
        provider.Dispose();
        folder.Dispose();
    }
}
