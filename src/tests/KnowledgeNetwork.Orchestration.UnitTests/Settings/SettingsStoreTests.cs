using System.Reflection;
using System.Text.Json;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Settings;
using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Settings;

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

        var listed = new FixedOptions<BoardListOptions>(new BoardListOptions());
        var store = NewStore(FileIn(folder), boards: listed);

        var wanted = EveryColumnSet();

        var stored = await store.SaveAsync(new ToolSettings { Boards = OneBoard(wanted) });

        // Saving copies the mapping, so a moment that copy forgets is silently dropped here.
        AssertEveryColumnSurvived(wanted, stored.Boards[0].StatusMapping);

        // And reading copies it again, separately: lay the saved list over the options the way
        // the file watcher would, then read it back.
        listed.CurrentValue = new BoardListOptions { Boards = stored.Boards };

        AssertEveryColumnSurvived(wanted, store.Read().Boards[0].StatusMapping);
    }

    [Fact]
    public async Task SaveAsync_TwoBoards_KeepsBothInOrderEachWithItsOwnMapping()
    {
        using var folder = new TempFolder();

        var listed = new FixedOptions<BoardListOptions>(new BoardListOptions());
        var store = NewStore(FileIn(folder), boards: listed);

        var stored = await store.SaveAsync(new ToolSettings
        {
            Boards =
            [
                new BoardEntry
                {
                    Board = new BoardOptions { Owner = "  someone ", ProjectNumber = 7 },
                    StatusMapping = new StatusMappingOptions { RunStarted = "In progress" },
                },
                new BoardEntry
                {
                    Board = new BoardOptions { Owner = "other", ProjectNumber = 2 },
                    StatusMapping = new StatusMappingOptions { RunStarted = "Doing" },
                },
            ],
        });

        stored.Boards.Select(entry => (entry.Board.Owner, entry.Board.ProjectNumber, entry.StatusMapping.RunStarted))
            .ShouldBe([("someone", 7, "In progress"), ("other", 2, "Doing")]);

        listed.CurrentValue = new BoardListOptions { Boards = stored.Boards };

        store.Read().Boards.Select(entry => (entry.Board.Owner, entry.Board.ProjectNumber, entry.StatusMapping.RunStarted))
            .ShouldBe([("someone", 7, "In progress"), ("other", 2, "Doing")]);
    }

    [Fact]
    public async Task SaveAsync_AnyBoards_WritesBoardsAndNoBoardOrStatusMapping()
    {
        // A file from before the list holds Board and StatusMapping at the top. The first save of
        // it must leave them out, or a later read could not tell which of the two the person meant.
        using var folder = new TempFolder();

        var file = FileIn(folder);
        var store = NewStore(file);

        await store.SaveAsync(new ToolSettings { Boards = OneBoard() });

        using var written = JsonDocument.Parse(await File.ReadAllTextAsync(file.SettingsFile));

        written.RootElement.TryGetProperty("Boards", out _).ShouldBeTrue();
        written.RootElement.TryGetProperty("Board", out _).ShouldBeFalse();
        written.RootElement.TryGetProperty("StatusMapping", out _).ShouldBeFalse();
    }

    [Fact]
    public void Read_NoBoardsListed_ReadsTheBoardAndMappingAsAListOfOne()
    {
        using var folder = new TempFolder();

        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions { RunStarted = " In progress " }));

        var read = store.Read().Boards.ShouldHaveSingleItem();

        (read.Board.Owner, read.Board.ProjectNumber, read.StatusMapping.RunStarted)
            .ShouldBe(("someone", 7, "In progress"));
    }

    [Fact]
    public async Task SaveAsync_EveryColumnBlank_StoresNothing()
    {
        using var folder = new TempFolder();

        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()));

        var stored = await store.SaveAsync(new ToolSettings { Boards = OneBoard(EveryColumnSet("   ")) });

        // Blank and whitespace both mean "write nothing", so a column somebody cleared does not
        // become an empty string that later code has to remember to test for.
        foreach (var column in Columns)
        {
            column.GetValue(stored.Boards[0].StatusMapping).ShouldBeNull();
        }
    }

    [Fact]
    public async Task SaveAsync_FileCarriesReviewRounds_DropsThem()
    {
        // Review rounds were a setting until the review loop took their place (ADR-008). A file
        // written back then still says how many under "Review", and nothing reads that section any
        // more, so the next save leaves it out rather than keeping a setting that looks as if it did
        // something. The rounds are a setting again, under "Runs" (ADR-013, addendum of 2026-10-13
        // on loop limits).
        using var folder = new TempFolder();

        var file = FileIn(folder);
        var path = file.SettingsFile;

        await File.WriteAllTextAsync(path, """{ "Review": { "Rounds": 2 } }""");

        var store = NewStore(file, new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()));

        await store.SaveAsync(new ToolSettings
        {
            Boards = OneBoard(),
        });

        (await File.ReadAllTextAsync(path)).ShouldNotContain("\"Review\"", Case.Sensitive);
    }

    [Fact]
    public async Task SaveAsync_JudgeSet_KeepsItAndTrimsTheNames()
    {
        using var folder = new TempFolder();

        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()));

        var stored = await store.SaveAsync(new ToolSettings
        {
            Boards = OneBoard(),
            Judge = new JudgeOptions
            {
                Agent = "  opencode  ",
                Model = "  a-model  ",
                TimeLimitMinutes = 7,
            },
        });

        stored.Judge.Agent.ShouldBe("opencode");
        stored.Judge.Model.ShouldBe("a-model");
        stored.Judge.TimeLimitMinutes.ShouldBe(7);
    }

    [Fact]
    public async Task SaveAsync_JudgeEffort_KeepsItTrimmedAndEmpty()
    {
        using var folder = new TempFolder();

        var judge = new FixedOptions<JudgeOptions>(new JudgeOptions());
        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()),
            judge: judge);

        var stored = await store.SaveAsync(new ToolSettings
        {
            Boards = OneBoard(),
            Judge = new JudgeOptions { Agent = "claude", Effort = "  high  " },
        });

        stored.Judge.Effort.ShouldBe("high");

        judge.CurrentValue = stored.Judge;

        store.Read().Judge.Effort.ShouldBe("high");

        var empty = await store.SaveAsync(new ToolSettings
        {
            Boards = OneBoard(),
            Judge = new JudgeOptions { Agent = "claude", Effort = "   " },
        });

        empty.Judge.Effort.ShouldBe("");

        judge.CurrentValue = empty.Judge;

        store.Read().Judge.Effort.ShouldBe("");
    }

    [Fact]
    public async Task SaveAsync_RunsAtOnceSet_KeepsIt()
    {
        // The store copies each section by hand, so a section it forgets is dropped before it
        // reaches the file, and the page shows the old value again after the next reload.
        using var folder = new TempFolder();

        var runs = new FixedOptions<RunOptions>(new RunOptions());
        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()),
            runs);

        var stored = await store.SaveAsync(new ToolSettings
        {
            Boards = OneBoard(),
            Runs = new RunOptions { RunsAtOnce = 2 },
        });

        stored.Runs.RunsAtOnce.ShouldBe(2);

        // Reading copies it again, separately: lay the saved value over the options the way the
        // file watcher would, then read it back.
        runs.CurrentValue = stored.Runs;

        store.Read().Runs.RunsAtOnce.ShouldBe(2);
    }

    [Fact]
    public void Read_NoRunsSection_ReadsFive()
    {
        // A settings file written before this setting existed has no Runs section, and a person
        // who never touched it must get the default rather than no limit or a limit of none.
        using var folder = new TempFolder();

        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()));

        store.Read().Runs.RunsAtOnce.ShouldBe(5);
    }

    [Fact]
    public async Task SaveAsync_SilenceMinutesSet_KeepsThem()
    {
        // The store copies each section by hand, so a field it forgets is dropped before it reaches
        // the file and the page shows the old value again after the next reload.
        using var folder = new TempFolder();

        var runs = new FixedOptions<RunOptions>(new RunOptions());
        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()),
            runs);

        var stored = await store.SaveAsync(new ToolSettings
        {
            Boards = OneBoard(),
            Runs = new RunOptions { RunsAtOnce = 2, SilenceNoteMinutes = 1, SilenceStopMinutes = 2 },
        });

        stored.Runs.SilenceNoteMinutes.ShouldBe(1);
        stored.Runs.SilenceStopMinutes.ShouldBe(2);

        runs.CurrentValue = stored.Runs;

        store.Read().Runs.SilenceNoteMinutes.ShouldBe(1);
        store.Read().Runs.SilenceStopMinutes.ShouldBe(2);
    }

    [Fact]
    public async Task SaveAsync_LoopLimitsSet_KeepsThem()
    {
        // Copied by hand like every other field, so one the store forgets never reaches the file.
        using var folder = new TempFolder();

        var runs = new FixedOptions<RunOptions>(new RunOptions());
        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()),
            runs);

        var stored = await store.SaveAsync(new ToolSettings
        {
            Boards = OneBoard(),
            Runs = new RunOptions { RunsAtOnce = 2, ReviewRounds = 8, CheckFixes = 4, ConflictRounds = 2 },
        });

        (stored.Runs.ReviewRounds, stored.Runs.CheckFixes, stored.Runs.ConflictRounds).ShouldBe((8, 4, 2));

        runs.CurrentValue = stored.Runs;
        var read = store.Read().Runs;

        (read.ReviewRounds, read.CheckFixes, read.ConflictRounds).ShouldBe((8, 4, 2));
    }

    [Fact]
    public async Task SaveAsync_DefaultLevelSet_KeepsIt()
    {
        using var folder = new TempFolder();

        var runs = new FixedOptions<RunOptions>(new RunOptions());
        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()),
            runs);

        var stored = await store.SaveAsync(new ToolSettings
        {
            Boards = OneBoard(),
            Runs = new RunOptions { RunsAtOnce = 2, Level = ReviewLevels.StrictName },
        });

        stored.Runs.Level.ShouldBe(ReviewLevels.StrictName);

        runs.CurrentValue = stored.Runs;

        store.Read().Runs.Level.ShouldBe(ReviewLevels.StrictName);
    }

    [Fact]
    public void Read_NoRunsSection_ReadsBalancedAsTheDefaultLevel()
    {
        using var folder = new TempFolder();

        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()));

        store.Read().Runs.Level.ShouldBe(ReviewLevels.BalancedName);
    }

    [Fact]
    public async Task SaveAsync_StepLimitsSet_KeepsThem()
    {
        // Copied by hand like every other field, so one the store forgets never reaches the file and
        // the page's next save writes the default over it.
        using var folder = new TempFolder();

        var runs = new FixedOptions<RunOptions>(new RunOptions());
        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()),
            runs);

        var stored = await store.SaveAsync(new ToolSettings
        {
            Boards = OneBoard(),
            Runs = new RunOptions
            {
                RunsAtOnce = 2,
                PrepareLimitMinutes = 40,
                LandLimitMinutes = 50,
                AfterStepLimitMinutes = 35,
            },
        });

        (stored.Runs.PrepareLimitMinutes, stored.Runs.LandLimitMinutes, stored.Runs.AfterStepLimitMinutes)
            .ShouldBe((40, 50, 35));

        runs.CurrentValue = stored.Runs;
        var read = store.Read().Runs;

        (read.PrepareLimitMinutes, read.LandLimitMinutes, read.AfterStepLimitMinutes).ShouldBe((40, 50, 35));
    }

    [Fact]
    public async Task SaveAsync_CancelLimitsSet_KeepsThem()
    {
        // Copied by hand like every other field, so one the store forgets never reaches the file and
        // the page's next save writes the default over it.
        using var folder = new TempFolder();

        var runs = new FixedOptions<RunOptions>(new RunOptions());
        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()),
            runs);

        var stored = await store.SaveAsync(new ToolSettings
        {
            Boards = OneBoard(),
            Runs = new RunOptions { RunsAtOnce = 2, CancelWaitSeconds = 20, CancelRecordLimitMinutes = 15 },
        });

        (stored.Runs.CancelWaitSeconds, stored.Runs.CancelRecordLimitMinutes).ShouldBe((20, 15));

        runs.CurrentValue = stored.Runs;
        var read = store.Read().Runs;

        (read.CancelWaitSeconds, read.CancelRecordLimitMinutes).ShouldBe((20, 15));
    }

    [Fact]
    public void Read_NoRunsSection_ReadsTheLoopsDefaults()
    {
        // The limits a run had before they were settings: five rounds of review, three of each other.
        using var folder = new TempFolder();

        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()));
        var read = store.Read().Runs;

        (read.ReviewRounds, read.CheckFixes, read.ConflictRounds).ShouldBe((5, 3, 3));
    }

    [Fact]
    public void Read_NoRunsSection_ReadsTwentyAndSixty()
    {
        using var folder = new TempFolder();

        var store = NewStore(
            FileIn(folder),
            new FixedOptions<StatusMappingOptions>(new StatusMappingOptions()));

        store.Read().Runs.SilenceNoteMinutes.ShouldBe(20);
        store.Read().Runs.SilenceStopMinutes.ShouldBe(60);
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

    private static DataFolder FileIn(TempFolder folder) => DataFolder.Resolve(folder.Path);

    private static SettingsStore NewStore(
        DataFolder file,
        FixedOptions<StatusMappingOptions>? mapping = null,
        FixedOptions<RunOptions>? runs = null,
        FixedOptions<JudgeOptions>? judge = null,
        FixedOptions<BoardListOptions>? boards = null) =>
        new(
            new ListedBoards(
                boards ?? new FixedOptions<BoardListOptions>(new BoardListOptions()),
                new FixedOptions<BoardOptions>(new BoardOptions { Owner = "someone", ProjectNumber = 7 }),
                mapping ?? new FixedOptions<StatusMappingOptions>(new StatusMappingOptions())),
            runs ?? new FixedOptions<RunOptions>(new RunOptions()),
            judge ?? new FixedOptions<JudgeOptions>(new JudgeOptions()),
            file,
            NullLogger<SettingsStore>.Instance);

    private static List<BoardEntry> OneBoard(StatusMappingOptions? mapping = null) =>
    [
        new BoardEntry
        {
            Board = new BoardOptions { Owner = "someone", ProjectNumber = 7 },
            StatusMapping = mapping ?? new StatusMappingOptions(),
        },
    ];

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
        Columns
            .Where(column => !Equals(column.GetValue(expected), column.GetValue(actual)))
            .Select(column => $"{column.Name}: expected '{column.GetValue(expected)}', got '{column.GetValue(actual)}'")
            .ShouldBeEmpty();
}
