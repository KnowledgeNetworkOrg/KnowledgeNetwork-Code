using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Settings;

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
    [InlineData("""{"runs":null}""", "The runs section is missing.")]
    [InlineData("""{"runs":{"runsAtOnce":5},"judge":null}""", "The judge section is missing.")]
    [InlineData("""{"runs":{"runsAtOnce":5},"computer":null}""", "The computer section is missing.")]
    [InlineData("""{"runs":{"runsAtOnce":5},"harnesses":null}""", "The harnesses section is missing.")]
    [InlineData("""{"runs":{"runsAtOnce":5},"chat":null}""", "The chat section is missing.")]
    public void WhyRefused_SectionSentAsNull_SaysWhichIsMissing(string body, string expected)
    {
        var settings = JsonSerializer.Deserialize<ToolSettings>(body, Web)!;

        settings.WhyRefused().ShouldBe(expected);
    }

    [Fact]
    public void WhyRefused_CompactionPointsSentAsNull_Refuses()
    {
        var settings = JsonSerializer.Deserialize<ToolSettings>(
            """{"runs":{"runsAtOnce":5},"harnesses":{"compactAt":null}}""", Web)!;

        settings.WhyRefused().ShouldBe("The harnesses' compaction points are missing.");
    }

    [Theory]
    [InlineData("claude", null)]
    [InlineData("claude", "")]
    [InlineData("claude", "  ")]
    [InlineData(null, "sonnet")]
    [InlineData("  ", "sonnet")]
    public void WhyRefused_AgentWithoutModelOrModelWithoutAgent_Refuses(string? agent, string? model)
    {
        var settings = Complete();
        settings.Chat = new ChatOptions { Agent = agent, Model = model };

        settings.WhyRefused().ShouldBe("Choose both an agent and a model for chat, or neither.");
    }

    [Theory]
    [InlineData("claude", "sonnet")]
    [InlineData(null, null)]
    [InlineData("", " ")]
    public void WhyRefused_ChatBothSetOrBothBlank_ReturnsNull(string? agent, string? model)
    {
        var settings = Complete();
        settings.Chat = new ChatOptions { Agent = agent, Model = model };

        settings.WhyRefused().ShouldBeNull();
    }

    [Theory]
    [InlineData("claude", "sonnet", "high")]
    [InlineData("claude", "sonnet", "banana")]
    [InlineData("claude", "sonnet", "  ")]
    [InlineData(null, null, "high")]
    public void WhyRefused_ChatEffortAnyText_ReturnsNull(string? agent, string? model, string? effort)
    {
        var settings = Complete();
        settings.Chat = new ChatOptions { Agent = agent, Model = model, Effort = effort };

        settings.WhyRefused().ShouldBeNull();
    }

    [Fact]
    public void WhyRefused_ChatSectionMissing_ReturnsNull()
    {
        var settings = JsonSerializer.Deserialize<ToolSettings>("""{"runs":{"runsAtOnce":5}}""", Web)!;

        settings.WhyRefused().ShouldBeNull();
    }

    [Theory]
    [InlineData(50_000)]
    [InlineData(1_000_001)]
    public void WhyRefused_CompactionPointOutOfRange_Refuses(int point)
    {
        var settings = Complete();
        settings.Harnesses = new HarnessOptions { CompactAt = { ["claude"] = point } };

        settings.WhyRefused().ShouldBe(
            "The compaction point for claude must be Auto, or between 100k and 1M tokens.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100_000)]
    [InlineData(1_000_000)]
    public void WhyRefused_CompactionPointInRange_ReturnsNull(int point)
    {
        var settings = Complete();
        settings.Harnesses = new HarnessOptions { CompactAt = { ["opencode"] = point } };

        settings.WhyRefused().ShouldBeNull();
    }

    [Fact]
    public void WhyRefused_BlankHarnessName_Refuses()
    {
        var settings = Complete();
        settings.Harnesses = new HarnessOptions { CompactAt = { ["  "] = 200_000 } };

        settings.WhyRefused().ShouldBe("A harness name is blank.");
    }

    [Fact]
    public void WhyRefused_BoardsSentAsNull_IsNotCarried()
    {
        var settings = JsonSerializer.Deserialize<ToolSettings>("""{"boards":null,"runs":{"runsAtOnce":5}}""", Web)!;

        settings.WhyRefused().ShouldBeNull();
    }

    [Fact]
    public void WhyRefused_BoardsCarried_Refuses()
    {
        var settings = JsonSerializer.Deserialize<ToolSettings>(
            """{"boards":[{"board":{"owner":"someone","projectNumber":7},"statusMapping":{}}],"runs":{"runsAtOnce":5}}""",
            Web)!;

        settings.WhyRefused().ShouldBe(
            "The board and its column mapping are read from each project's .kncode/settings.json, "
            + "and are changed there by pull request.");
    }

    [Fact]
    public void WhyRefused_BlankCheckoutPath_Refuses()
    {
        var settings = Complete();
        settings.Computer.HomeRepositories = ["C:/one", "  "];

        settings.WhyRefused().ShouldBe("A project's checkout path is blank.");
    }

    [Theory]
    [InlineData(@"C:\work\one", @"c:/WORK/one")]
    public void WhyRefused_DuplicateCheckoutPathWhateverTheCase_Refuses(string first, string second)
    {
        var settings = Complete();
        settings.Computer.HomeRepositories = [first, second];

        settings.WhyRefused().ShouldBe($"{Path.GetFullPath(second)} is listed twice. Each project needs its own checkout.");
    }

    [Fact]
    public void WhyRefused_TwoDifferentCheckouts_SavesThem()
    {
        var settings = Complete();
        settings.Computer.HomeRepositories = ["C:/one", "C:/two"];

        settings.WhyRefused().ShouldBeNull();
    }

    [Fact]
    public void WhyRefused_RunsAtOnceBelowOne_Refuses()
    {
        var settings = Complete();
        settings.Runs = new RunOptions { RunsAtOnce = 0 };

        settings.WhyRefused().ShouldBe("Runs at once must be 1 or more.");
    }

    [Theory]
    [InlineData(-1, 60)]
    [InlineData(20, -1)]
    public void WhyRefused_SilenceBelowZero_Refuses(int note, int stop)
    {
        var settings = Complete();
        settings.Runs = new RunOptions { RunsAtOnce = 2, SilenceNoteMinutes = note, SilenceStopMinutes = stop };

        settings.WhyRefused().ShouldBe("Silence lengths must be 0 or more minutes.");
    }

    [Theory]
    [InlineData(20, 20)]
    [InlineData(30, 20)]
    public void WhyRefused_StopNotAboveNote_Refuses(int note, int stop)
    {
        var settings = Complete();
        settings.Runs = new RunOptions { RunsAtOnce = 2, SilenceNoteMinutes = note, SilenceStopMinutes = stop };

        settings.WhyRefused().ShouldBe("The second silence must be longer than the first.");
    }

    [Fact]
    public void WhyRefused_NegativeDaysToRelease_Refuses()
    {
        var settings = Complete();
        settings.Runs = new RunOptions { RunsAtOnce = 2, ReleaseEndedRunsAfterDays = -1 };

        settings.WhyRefused().ShouldBe(
            "The number of days must be 0 or more. 0 means ended runs are never released.");
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(30, 0)]
    [InlineData(0, 0)]
    public void WhyRefused_OneSilenceOff_SavesIt(int note, int stop)
    {
        var settings = Complete();
        settings.Runs = new RunOptions { RunsAtOnce = 2, SilenceNoteMinutes = note, SilenceStopMinutes = stop };

        settings.WhyRefused().ShouldBeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void WhyRefused_JudgeTimeLimitBelowOne_Refuses(int minutes)
    {
        var settings = Complete();
        settings.Judge = new JudgeOptions { TimeLimitMinutes = minutes };

        settings.WhyRefused().ShouldBe("The conflict judge's time limit must be 1 minute or more.");
    }

    [Fact]
    public void WhyRefused_EverySectionSensible_SavesThem()
    {
        Complete().WhyRefused().ShouldBeNull();
    }

    [Fact]
    public void WhyRefused_PickedBranchesMissing_Refuses()
    {
        var settings = Complete();
        settings.Computer.PickedBranches = null!;

        settings.WhyRefused().ShouldBe("The computer's picked branches are missing.");
    }

    [Fact]
    public void WhyRefused_BlankPickedBranch_Refuses()
    {
        var settings = Complete();
        settings.Computer.PickedBranches = [new PickedBranch { Path = @"C:\one", Branch = " " }];

        settings.WhyRefused().ShouldBe(
            "A project's branch cannot be blank. Pick a branch, or pick the default branch.");
    }

    [Fact]
    public void WhyRefused_PickedBranchWithoutAPath_Refuses()
    {
        var settings = Complete();
        settings.Computer.PickedBranches = [new PickedBranch { Path = "", Branch = "main" }];

        settings.WhyRefused().ShouldBe("A picked branch has no checkout path.");
    }

    [Theory]
    [InlineData(@"C:\work\one", @"c:/WORK/one")]
    public void WhyRefused_TwoBranchesForOneCheckout_Refuses(string first, string second)
    {
        var settings = Complete();
        settings.Computer.PickedBranches =
        [
            new PickedBranch { Path = first, Branch = "main" },
            new PickedBranch { Path = second, Branch = "release" },
        ];

        settings.WhyRefused().ShouldBe($"{Path.GetFullPath(second)} has two branches picked. Pick one.");
    }

    private static ToolSettings Complete() => new()
    {
        Computer = new ComputerOptions { Name = "computer" },
        Runs = new RunOptions { RunsAtOnce = 2 },
    };
}
