using System.Text.Json;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Settings;
using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Settings;

/// <summary>Reading and writing the user file and the computer file.</summary>
public sealed class SettingsStoreTests
{
    [Fact]
    public async Task SaveAsync_ComputerSettings_GoToTheComputerFileOnly()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await store.SaveAsync(new ToolSettings
        {
            Computer = new ComputerOptions { Name = "study", HomeRepositories = [" C:/work/one "] },
            Runs = new RunOptions { RunsAtOnce = 3 },
        });

        var computer = await Read(folder, store.ComputerFilePath);
        var user = await Read(folder, store.UserFilePath);

        computer.RootElement.GetProperty("Computer").GetProperty("Name").GetString().ShouldBe("study");
        computer.RootElement.GetProperty("Computer").GetProperty("HomeRepositories")[0].GetString()
            .ShouldBe("C:/work/one");
        computer.RootElement.GetProperty("Runs").GetProperty("RunsAtOnce").GetInt32().ShouldBe(3);

        user.RootElement.TryGetProperty("Computer", out _).ShouldBeFalse();
        user.RootElement.TryGetProperty("Runs", out var runs).ShouldBeTrue();
        runs.TryGetProperty("RunsAtOnce", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task SaveAsync_SilenceAndTimeLimits_GoToTheUserFile()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await store.SaveAsync(new ToolSettings
        {
            Runs = new RunOptions { SilenceNoteMinutes = 1, SilenceStopMinutes = 2, PrepareLimitMinutes = 40 },
            Judge = new JudgeOptions { TimeLimitMinutes = 7 },
        });

        var user = await Read(folder, store.UserFilePath);
        var runs = user.RootElement.GetProperty("Runs");
        var judge = user.RootElement.GetProperty("Judge");

        runs.GetProperty("SilenceNoteMinutes").GetInt32().ShouldBe(1);
        runs.GetProperty("SilenceStopMinutes").GetInt32().ShouldBe(2);
        runs.GetProperty("PrepareLimitMinutes").GetInt32().ShouldBe(40);
        judge.GetProperty("TimeLimitMinutes").GetInt32().ShouldBe(7);
    }

    [Fact]
    public async Task SaveAsync_HeldValueEqualsTheDefault_IsLeftOut()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await store.SaveAsync(new ToolSettings { Runs = new RunOptions() });

        var runs = (await Read(folder, store.UserFilePath)).RootElement.GetProperty("Runs");

        runs.TryGetProperty("ReviewRounds", out _).ShouldBeFalse();
        runs.TryGetProperty("CheckFixes", out _).ShouldBeFalse();
        runs.TryGetProperty("ConflictRounds", out _).ShouldBeFalse();
        runs.TryGetProperty("Level", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task SaveAsync_HeldValueSetBackToTheDefault_IsRemoved()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await store.SaveAsync(new ToolSettings
        {
            Runs = new RunOptions { ReviewRounds = 8, Level = ReviewLevels.StrictName },
        });

        var written = (await Read(folder, store.UserFilePath)).RootElement.GetProperty("Runs");
        written.GetProperty("ReviewRounds").GetInt32().ShouldBe(8);
        written.GetProperty("Level").GetString().ShouldBe(ReviewLevels.StrictName);

        await store.SaveAsync(new ToolSettings { Runs = new RunOptions() });

        var removed = (await Read(folder, store.UserFilePath)).RootElement.GetProperty("Runs");
        removed.TryGetProperty("ReviewRounds", out _).ShouldBeFalse();
        removed.TryGetProperty("Level", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task SaveAsync_OnlyTheJudgeEffortChanged_WritesTheWholeJudge()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await store.SaveAsync(new ToolSettings
        {
            Judge = new JudgeOptions
            {
                Agent = "opencode",
                Model = "opencode-go/deepseek-v4.1-flash",
                Effort = "  high  ",
            },
        });

        var judge = (await Read(folder, store.UserFilePath)).RootElement.GetProperty("Judge");

        judge.GetProperty("Agent").GetString().ShouldBe("opencode");
        judge.GetProperty("Model").GetString().ShouldBe("opencode-go/deepseek-v4.1-flash");
        judge.GetProperty("Effort").GetString().ShouldBe("high");
    }

    [Fact]
    public async Task SaveAsync_NoJudge_IsWrittenAsOffAndReadsBackAsNoJudge()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await store.SaveAsync(new ToolSettings
        {
            Judge = new JudgeOptions { Agent = "", Model = "a-model", Effort = "high" },
        });

        var judge = (await Read(folder, store.UserFilePath)).RootElement.GetProperty("Judge");

        judge.GetProperty("Agent").GetString().ShouldBe("off");

        var options = new JudgeOptions { Agent = judge.GetProperty("Agent").GetString() };
        new JudgeOffReading().PostConfigure(null, options);

        options.Agent.ShouldBe("");
        JudgePick.From(options).ShouldBeNull();
    }

    [Fact]
    public async Task SaveAsync_UnknownKeys_Survive()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await File.WriteAllTextAsync(
            store.UserFilePath,
            """{ "Review": { "Rounds": 2 }, "Runs": { "SomethingNew": 4 }, "Board": { "Owner": "kept" } }""");
        await File.WriteAllTextAsync(
            store.ComputerFilePath,
            """{ "Computer": { "SomethingElse": true }, "Runs": { "AlsoNew": 9 } }""");

        await store.SaveAsync(new ToolSettings());

        var user = (await Read(folder, store.UserFilePath)).RootElement;
        var computer = (await Read(folder, store.ComputerFilePath)).RootElement;

        user.GetProperty("Review").GetProperty("Rounds").GetInt32().ShouldBe(2);
        user.GetProperty("Runs").GetProperty("SomethingNew").GetInt32().ShouldBe(4);
        user.GetProperty("Board").GetProperty("Owner").GetString().ShouldBe("kept");
        computer.GetProperty("Computer").GetProperty("SomethingElse").GetBoolean().ShouldBeTrue();
        computer.GetProperty("Runs").GetProperty("AlsoNew").GetInt32().ShouldBe(9);
    }

    [Fact]
    public void Read_NoFiles_GivesTheShippedDefaults()
    {
        using var folder = new TempFolder();

        var read = NewStore(folder).Read();

        read.Boards.ShouldBeNull();
        read.Computer.Name.ShouldBe(Environment.MachineName);
        read.Computer.HomeRepositories.ShouldBeEmpty();
        read.Runs.RunsAtOnce.ShouldBe(5);
        read.Runs.SilenceNoteMinutes.ShouldBe(20);
        read.Runs.Level.ShouldBe(ReviewLevels.BalancedName);
        read.Judge.Agent.ShouldBe("opencode");
    }

    [Fact]
    public void Read_TheMonitorsInForce_GivesTheirValues()
    {
        using var folder = new TempFolder();
        var computer = new FixedOptions<ComputerOptions>(
            new ComputerOptions { Name = "laptop", HomeRepositories = ["C:/one"] });

        var read = NewStore(folder, computer: computer).Read();

        read.Computer.Name.ShouldBe("laptop");
        read.Computer.HomeRepositories.ShouldBe(["C:/one"]);
    }

    [Fact]
    public async Task SaveAsync_PickedBranches_GoToTheComputerFileAsPathAndBranch()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await store.SaveAsync(new ToolSettings
        {
            Computer = new ComputerOptions
            {
                PickedBranches = [new PickedBranch { Path = @"C:\work\one", Branch = " release " }],
            },
            Runs = new RunOptions { RunsAtOnce = 1 },
        });

        var computer = await Read(folder, store.ComputerFilePath);
        var pick = computer.RootElement.GetProperty("Computer").GetProperty("PickedBranches")[0];

        pick.GetProperty("Path").GetString().ShouldBe(@"C:\work\one");
        pick.GetProperty("Branch").GetString().ShouldBe("release");
    }

    [Fact]
    public async Task SaveAsync_NoPickedBranches_WritesAnEmptyArray()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await store.SaveAsync(new ToolSettings { Runs = new RunOptions { RunsAtOnce = 1 } });

        var computer = await Read(folder, store.ComputerFilePath);

        computer.RootElement.GetProperty("Computer").GetProperty("PickedBranches")
            .GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public void Read_ComputerOptionsWithoutPicks_GivesAnEmptyList()
    {
        using var folder = new TempFolder();

        NewStore(folder, computer: new FixedOptions<ComputerOptions>(new ComputerOptions()))
            .Read().Computer.PickedBranches.ShouldBeEmpty();
    }

    private static SettingsStore NewStore(
        TempFolder folder,
        FixedOptions<RunOptions>? runs = null,
        FixedOptions<JudgeOptions>? judge = null,
        FixedOptions<ComputerOptions>? computer = null) =>
        new(
            runs ?? new FixedOptions<RunOptions>(new RunOptions()),
            judge ?? new FixedOptions<JudgeOptions>(new JudgeOptions()),
            computer ?? new FixedOptions<ComputerOptions>(new ComputerOptions()),
            UserFolder.Resolve(folder.Path),
            NullLogger<SettingsStore>.Instance);

    private static async Task<JsonDocument> Read(TempFolder folder, string path)
    {
        File.Exists(path).ShouldBeTrue($"{path} was not written under {folder.Path}.");

        return JsonDocument.Parse(await File.ReadAllTextAsync(path));
    }
}
