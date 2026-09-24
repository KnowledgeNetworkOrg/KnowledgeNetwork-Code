using System.Reflection;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Reading and writing the settings file, and in particular the status mapping the page edits.
/// </summary>
/// <remarks>
/// The store copies the mapping field by field on the way in and on the way out, which is exactly
/// the shape of omission that loses a moment in silence: the page shows it, the person sets it, and
/// the value is dropped before it reaches the file.
/// <para>
/// The column values here are read off the model by reflection rather than written out as a list of
/// moments, and that is the point of the test rather than a detail. A written-out list makes this
/// test pass on the day a new moment is added and forgotten: the new moment is unset on both sides,
/// so the two compare equal while the column is silently unkeepable — which is the very bug this
/// test exists to catch. Driving it from <see cref="StatusMappingOptions"/>'s own properties means a
/// new moment arrives here set, and fails loudly if the store drops it.
/// </para>
/// </remarks>
public sealed class SettingsStoreTests
{
    [Fact]
    public async Task SaveAsync_EveryColumnSet_KeepsEveryColumn()
    {
        using var folder = new TempFolder();

        var mapping = new FixedOptions<StatusMappingOptions>(new StatusMappingOptions());
        var store = NewStore(FileIn(folder), mapping);

        var wanted = EveryColumnSet();

        var stored = await store.SaveAsync(new ToolSettings
        {
            Board = new BoardOptions { Owner = "someone", ProjectNumber = 7 },
            StatusMapping = wanted,
        });

        // Saving copies the mapping, so a moment that copy forgets is silently dropped here.
        AssertEveryColumnSurvived(wanted, stored.StatusMapping);

        // And reading copies it again, separately: lay the saved values over the options the way
        // the file watcher would, then read them back.
        mapping.CurrentValue = stored.StatusMapping;

        AssertEveryColumnSurvived(wanted, store.Read().StatusMapping);
    }

    [Fact]
    public async Task SaveAsync_EveryColumnBlank_StoresNothing()
    {
        using var folder = new TempFolder();

        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()));

        var stored = await store.SaveAsync(new ToolSettings
        {
            Board = new BoardOptions { Owner = "someone", ProjectNumber = 7 },
            StatusMapping = EveryColumnSet("   "),
        });

        // Blank and whitespace both mean "write nothing", so a column somebody cleared does not
        // become an empty string that later code has to remember to test for.
        foreach (var column in Columns)
        {
            Assert.Null(column.GetValue(stored.StatusMapping));
        }
    }

    [Fact]
    public async Task SaveAsync_FileCarriesReviewRounds_DropsThem()
    {
        // Review rounds were a setting until the review loop took their place (ADR-008). A file
        // written back then still says how many, and nothing reads the number any more, so the
        // next save leaves it out rather than keeping a setting that looks as if it did something.
        using var folder = new TempFolder();

        var file = FileIn(folder);
        var path = file.CurrentValue.SettingsFile!;

        await File.WriteAllTextAsync(path, """{ "Review": { "Rounds": 2 } }""");

        var store = NewStore(file, new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()));

        await store.SaveAsync(new ToolSettings
        {
            Board = new BoardOptions { Owner = "someone", ProjectNumber = 7 },
        });

        Assert.DoesNotContain("Rounds", await File.ReadAllTextAsync(path));
    }

    /// <summary>
    /// Every moment the model has, as the model declares them rather than as a test writes them.
    /// </summary>
    /// <remarks>
    /// Every string property of <see cref="StatusMappingOptions"/> is a moment; there is no other.
    /// Reflection over the properties is what keeps this list honest, so it is deliberately not a
    /// second hand-written list that could disagree with the first.
    /// </remarks>
    private static readonly PropertyInfo[] Columns = typeof(StatusMappingOptions)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(property => property.PropertyType == typeof(string))
        .ToArray();

    private static FixedOptions<SettingsFileOptions> FileIn(TempFolder folder) =>
        new(new SettingsFileOptions { SettingsFile = Path.Combine(folder.Path, "settings.json") });

    private static SettingsStore NewStore(
        FixedOptions<SettingsFileOptions> file,
        FixedOptions<StatusMappingOptions> mapping) =>
        new(
            new FixedOptions<BoardOptions>(new BoardOptions { Owner = "someone", ProjectNumber = 7 }),
            mapping,
            file,
            NullLogger<SettingsStore>.Instance);

    /// <summary>A mapping with a distinct, non-blank column set on every moment the model has.</summary>
    private static StatusMappingOptions EveryColumnSet(string? value = null)
    {
        var mapping = new StatusMappingOptions();

        foreach (var column in Columns)
        {
            column.SetValue(mapping, value ?? $"column-{column.Name}");
        }

        return mapping;
    }

    /// <summary>Checks every moment's column survived, naming any that did not.</summary>
    private static void AssertEveryColumnSurvived(StatusMappingOptions expected, StatusMappingOptions actual) =>
        Assert.Empty(Columns
            .Where(column => !Equals(column.GetValue(expected), column.GetValue(actual)))
            .Select(column => $"{column.Name}: expected '{column.GetValue(expected)}', got '{column.GetValue(actual)}'"));
}
