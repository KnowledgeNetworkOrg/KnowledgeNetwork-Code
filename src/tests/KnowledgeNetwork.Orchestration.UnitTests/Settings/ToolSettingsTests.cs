using System.Text.Json;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Settings;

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
    [InlineData("""{"boards":null,"runs":{"runsAtOnce":5}}""", "The boards section is missing.")]
    [InlineData("""{"boards":[null],"runs":{"runsAtOnce":5}}""", "The board section of board 1 is missing.")]
    [InlineData("""{"boards":[{"board":{"owner":"someone","projectNumber":7},"statusMapping":{}},{"board":null,"statusMapping":{}}],"runs":{"runsAtOnce":5}}""", "The board section of board 2 is missing.")]
    [InlineData("""{"boards":[{"board":{"owner":"someone","projectNumber":7},"statusMapping":{}},{"board":{"owner":"other","projectNumber":8},"statusMapping":null}],"runs":{"runsAtOnce":5}}""", "The status mapping section of board 2 is missing.")]
    [InlineData("""{"boards":[{"board":{"owner":"someone","projectNumber":7},"statusMapping":{}}],"runs":null}""", "The runs section is missing.")]
    [InlineData("""{"boards":[{"board":{"owner":"someone","projectNumber":7},"statusMapping":{}}],"runs":{"runsAtOnce":5},"judge":null}""", "The judge section is missing.")]
    public void WhyRefused_SectionSentAsNull_SaysWhichIsMissing(string body, string expected)
    {
        var settings = JsonSerializer.Deserialize<ToolSettings>(body, Web)!;

        settings.WhyRefused().ShouldBe(expected);
    }

    [Fact]
    public void WhyRefused_NoBoards_Refuses()
    {
        var settings = Complete();
        settings.Boards = [];

        settings.WhyRefused().ShouldBe("At least one board is needed.");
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

    [Fact]
    public void WhyRefused_NoBoardOwner_Refuses()
    {
        var settings = Complete();
        settings.Boards[0].Board = new BoardOptions { Owner = " ", ProjectNumber = 7 };

        settings.WhyRefused().ShouldStartWith("A board owner is needed", Case.Sensitive);
    }

    [Fact]
    public void WhyRefused_NoProjectNumberOnSecondOfTwoBoards_NamesTheBoard()
    {
        var settings = Complete();
        settings.Boards.Add(new BoardEntry { Board = new BoardOptions { Owner = "other", ProjectNumber = 0 } });

        settings.WhyRefused().ShouldBe(
            "Board 2: A project number is needed. It is the number in the project's own URL, not its id.");
    }

    [Fact]
    public void WhyRefused_NoProjectNumberOnOnlyBoard_DoesNotNameTheBoard()
    {
        var settings = Complete();
        settings.Boards[0].Board = new BoardOptions { Owner = "someone", ProjectNumber = 0 };

        settings.WhyRefused().ShouldBe(
            "A project number is needed. It is the number in the project's own URL, not its id.");
    }

    [Fact]
    public void WhyRefused_SameBoardTwiceWhateverTheCaseAndSpaces_Refuses()
    {
        var settings = Complete();
        settings.Boards.Add(new BoardEntry { Board = new BoardOptions { Owner = "  SomeOne ", ProjectNumber = 7 } });

        settings.WhyRefused().ShouldBe(
            "someone #7 is listed twice. Each board can be listed once, because each has one column mapping.");
    }

    [Fact]
    public void WhyRefused_SameOwnerOnTwoProjects_SavesThem()
    {
        var settings = Complete();
        settings.Boards.Add(new BoardEntry { Board = new BoardOptions { Owner = "someone", ProjectNumber = 8 } });

        settings.WhyRefused().ShouldBeNull();
    }

    [Theory]
    [InlineData(0, 3, 3)]
    [InlineData(5, 0, 3)]
    [InlineData(5, 3, 0)]
    public void WhyRefused_LoopRoundsBelowOne_Refuses(int review, int check, int conflict)
    {
        // A loop with no rounds would ask the person before trying anything; that is a run without
        // the loop, which the workflow says, not a setting.
        var settings = Complete();
        settings.Runs = new RunOptions { RunsAtOnce = 2, ReviewRounds = review, CheckFixes = check, ConflictRounds = conflict };

        settings.WhyRefused().ShouldBe("Each loop's rounds must be 1 or more.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("Sometimes")]
    public void WhyRefused_UnknownDefaultLevel_Refuses(string level)
    {
        var settings = Complete();
        settings.Runs = new RunOptions { RunsAtOnce = 2, Level = level };

        settings.WhyRefused().ShouldBe(
            "The default review level must be one of Exhaustive, Strict, Balanced, Lenient, Minimal.");
    }

    [Fact]
    public void WhyRefused_EachLevel_AcceptsIt()
    {
        foreach (var level in ReviewLevels.All)
        {
            var settings = Complete();
            settings.Runs = new RunOptions { RunsAtOnce = 2, Level = level.Name };

            settings.WhyRefused().ShouldBeNull();
        }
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

    private static ToolSettings Complete() => new()
    {
        Boards = [new BoardEntry { Board = new BoardOptions { Owner = "someone", ProjectNumber = 7 } }],
        Runs = new RunOptions { RunsAtOnce = 2 },
    };
}
