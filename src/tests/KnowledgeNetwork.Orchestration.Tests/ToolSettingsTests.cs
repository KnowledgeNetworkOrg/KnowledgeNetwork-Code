using System.Text.Json;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Settings;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Which settings the Settings page may save, and the sentence a refused save is told.
/// </summary>
/// <remarks>
/// The bodies are read the way the web host reads a request, because a section sent as null only
/// exists after that reading: the model's own defaults never leave one null.
/// </remarks>
public sealed class ToolSettingsTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("""{"board":null,"statusMapping":{},"runs":{"runsAtOnce":5}}""", "The board section is missing.")]
    [InlineData("""{"board":{"owner":"someone","projectNumber":7},"statusMapping":null,"runs":{"runsAtOnce":5}}""", "The status mapping section is missing.")]
    [InlineData("""{"board":{"owner":"someone","projectNumber":7},"statusMapping":{},"runs":null}""", "The runs section is missing.")]
    public void WhyRefused_SectionSentAsNull_SaysWhichIsMissing(string body, string expected)
    {
        var settings = JsonSerializer.Deserialize<ToolSettings>(body, Web)!;

        Assert.Equal(expected, settings.WhyRefused());
    }

    [Fact]
    public void WhyRefused_RunsAtOnceBelowOne_Refuses()
    {
        var settings = Complete();
        settings.Runs = new RunOptions { RunsAtOnce = 0 };

        Assert.Equal("Runs at once must be 1 or more.", settings.WhyRefused());
    }

    [Fact]
    public void WhyRefused_NoBoardOwner_Refuses()
    {
        var settings = Complete();
        settings.Board = new BoardOptions { Owner = " ", ProjectNumber = 7 };

        Assert.StartsWith("A board owner is needed", settings.WhyRefused());
    }

    [Fact]
    public void WhyRefused_EverySectionSensible_SavesThem()
    {
        Assert.Null(Complete().WhyRefused());
    }

    private static ToolSettings Complete() => new()
    {
        Board = new BoardOptions { Owner = "someone", ProjectNumber = 7 },
        Runs = new RunOptions { RunsAtOnce = 2 },
    };
}
