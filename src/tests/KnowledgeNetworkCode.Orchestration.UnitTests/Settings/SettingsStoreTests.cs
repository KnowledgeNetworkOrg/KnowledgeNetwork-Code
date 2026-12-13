using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Settings;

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
        computer.RootElement.GetProperty("Runs").TryGetProperty("ReleaseEndedRunsAfterDays", out _)
            .ShouldBeFalse();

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
            Runs = new RunOptions
            {
                SilenceNoteMinutes = 1,
                SilenceStopMinutes = 2,
                ReleaseEndedRunsAfterDays = 30,
                PrepareLimitMinutes = 40,
            },
            Judge = new JudgeOptions { TimeLimitMinutes = 7 },
        });

        var user = await Read(folder, store.UserFilePath);
        var runs = user.RootElement.GetProperty("Runs");
        var judge = user.RootElement.GetProperty("Judge");

        runs.GetProperty("SilenceNoteMinutes").GetInt32().ShouldBe(1);
        runs.GetProperty("SilenceStopMinutes").GetInt32().ShouldBe(2);
        runs.GetProperty("ReleaseEndedRunsAfterDays").GetInt32().ShouldBe(30);
        runs.GetProperty("PrepareLimitMinutes").GetInt32().ShouldBe(40);
        judge.GetProperty("TimeLimitMinutes").GetInt32().ShouldBe(7);
    }

    [Fact]
    public async Task SaveAsync_CompactionPoints_GoToTheUserFile()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await store.SaveAsync(new ToolSettings
        {
            Harnesses = new HarnessOptions
            {
                CompactAt = { ["claude"] = 200_000, ["opencode"] = 0 },
            },
        });

        var points = (await Read(folder, store.UserFilePath))
            .RootElement.GetProperty("Harnesses")
            .GetProperty("CompactAt");

        points.GetProperty("claude").GetInt32().ShouldBe(200_000);
        points.TryGetProperty("opencode", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task SaveAsync_ChatChosen_GoesToTheUserFileTrimmed()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await store.SaveAsync(new ToolSettings
        {
            Chat = new ChatOptions { Agent = " claude ", Model = " sonnet " },
        });

        var chat = (await Read(folder, store.UserFilePath)).RootElement.GetProperty("Chat");

        chat.GetProperty("Agent").GetString().ShouldBe("claude");
        chat.GetProperty("Model").GetString().ShouldBe("sonnet");

        (await Read(folder, store.ComputerFilePath)).RootElement
            .TryGetProperty("Chat", out _)
            .ShouldBeFalse();
    }

    [Fact]
    public async Task SaveAsync_ChatBlank_LeavesTheSectionOut()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await File.WriteAllTextAsync(
            store.UserFilePath,
            """{ "Chat": { "Agent": "claude", "Model": "sonnet" } }""");

        await store.SaveAsync(new ToolSettings { Chat = new ChatOptions { Agent = " ", Model = "" } });

        (await Read(folder, store.UserFilePath)).RootElement
            .TryGetProperty("Chat", out _)
            .ShouldBeFalse();
    }

    [Fact]
    public async Task SaveAsync_ChatBesideAnUnknownKey_ReplacesThePairAndKeepsTheKey()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await File.WriteAllTextAsync(
            store.UserFilePath,
            """{ "Chat": { "Agent": "claude", "Model": "sonnet", "SomethingNew": 3 } }""");

        await store.SaveAsync(new ToolSettings
        {
            Chat = new ChatOptions { Agent = "opencode", Model = "big-pickle" },
        });

        var replaced = (await Read(folder, store.UserFilePath)).RootElement.GetProperty("Chat");

        replaced.GetProperty("Agent").GetString().ShouldBe("opencode");
        replaced.GetProperty("Model").GetString().ShouldBe("big-pickle");
        replaced.GetProperty("SomethingNew").GetInt32().ShouldBe(3);

        await store.SaveAsync(new ToolSettings { Chat = new ChatOptions() });

        var cleared = (await Read(folder, store.UserFilePath)).RootElement.GetProperty("Chat");

        cleared.TryGetProperty("Agent", out _).ShouldBeFalse();
        cleared.TryGetProperty("Model", out _).ShouldBeFalse();
        cleared.GetProperty("SomethingNew").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task SaveAsync_ChatEffortChosen_GoesToTheUserFileTrimmed()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await store.SaveAsync(new ToolSettings
        {
            Chat = new ChatOptions { Agent = "claude", Model = "sonnet", Effort = " high " },
        });

        var chat = (await Read(folder, store.UserFilePath)).RootElement.GetProperty("Chat");

        chat.GetProperty("Agent").GetString().ShouldBe("claude");
        chat.GetProperty("Model").GetString().ShouldBe("sonnet");
        chat.GetProperty("Effort").GetString().ShouldBe("high");

        (await Read(folder, store.ComputerFilePath)).RootElement
            .TryGetProperty("Chat", out _)
            .ShouldBeFalse();
    }

    [Fact]
    public async Task SaveAsync_ChatEffortBlank_RemovesTheKeyAndKeepsThePair()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await File.WriteAllTextAsync(
            store.UserFilePath,
            """{ "Chat": { "Agent": "claude", "Model": "sonnet", "Effort": "high" } }""");

        await store.SaveAsync(new ToolSettings
        {
            Chat = new ChatOptions { Agent = "claude", Model = "sonnet", Effort = " " },
        });

        var chat = (await Read(folder, store.UserFilePath)).RootElement.GetProperty("Chat");

        chat.TryGetProperty("Effort", out _).ShouldBeFalse();
        chat.GetProperty("Agent").GetString().ShouldBe("claude");
        chat.GetProperty("Model").GetString().ShouldBe("sonnet");
    }

    [Fact]
    public async Task SaveAsync_OutOfRangeCompactionPoint_IsStoredAsTheNearestPoint()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await store.SaveAsync(new ToolSettings
        {
            Harnesses = new HarnessOptions { CompactAt = { ["claude"] = 50_000 } },
        });

        var points = (await Read(folder, store.UserFilePath))
            .RootElement.GetProperty("Harnesses")
            .GetProperty("CompactAt");

        points.GetProperty("claude").GetInt32().ShouldBe(100_000);
    }

    [Fact]
    public async Task SaveAsync_AllCompactionPointsAuto_LeavesTheSectionOut()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await store.SaveAsync(new ToolSettings
        {
            Harnesses = new HarnessOptions { CompactAt = { ["claude"] = 0 } },
        });

        (await Read(folder, store.UserFilePath)).RootElement
            .TryGetProperty("Harnesses", out _)
            .ShouldBeFalse();
    }

    [Fact]
    public void Read_CompactionPointInForce_GivesIt()
    {
        using var folder = new TempFolder();

        var read = NewStore(
            folder,
            harnesses: new FixedOptions<HarnessOptions>(
                new HarnessOptions { CompactAt = { ["opencode"] = 400_000 } })).Read();

        read.Harnesses.CompactAt["opencode"].ShouldBe(400_000);
    }

    [Theory]
    [InlineData(50_000, 100_000)]
    [InlineData(1_500_000, 1_000_000)]
    [InlineData(-1, 0)]
    public void Read_CompactionPointOutOfRange_GivesTheNearestUsablePoint(
        int saved,
        int expected)
    {
        using var folder = new TempFolder();

        var read = NewStore(
            folder,
            harnesses: new FixedOptions<HarnessOptions>(
                new HarnessOptions { CompactAt = { ["claude"] = saved } })).Read();

        read.Harnesses.CompactAt["claude"].ShouldBe(expected);
    }

    [Fact]
    public void Read_NullCompactionPoints_GivesNone()
    {
        using var folder = new TempFolder();

        var read = NewStore(
            folder,
            harnesses: new FixedOptions<HarnessOptions>(new HarnessOptions { CompactAt = null! })).Read();

        read.Harnesses.CompactAt.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(" claude ", " sonnet ", "claude", "sonnet")]
    [InlineData("claude", " ", "claude", null)]
    [InlineData(null, null, null, null)]
    public void Read_ChatInForce_GivesItTrimmedAndBlankAsUnset(
        string? agent,
        string? model,
        string? expectedAgent,
        string? expectedModel)
    {
        using var folder = new TempFolder();

        var read = NewStore(
            folder,
            chat: new FixedOptions<ChatOptions>(new ChatOptions { Agent = agent, Model = model })).Read();

        read.Chat.Agent.ShouldBe(expectedAgent);
        read.Chat.Model.ShouldBe(expectedModel);
    }

    [Theory]
    [InlineData(" high ", "high")]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void Read_ChatEffortInForce_GivesItTrimmedAndBlankAsUnset(string? effort, string? expected)
    {
        using var folder = new TempFolder();

        var read = NewStore(
            folder,
            chat: new FixedOptions<ChatOptions>(new ChatOptions { Effort = effort })).Read();

        read.Chat.Effort.ShouldBe(expected);
    }

    [Fact]
    public async Task SaveAsync_UnknownKeys_Survive()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await File.WriteAllTextAsync(
            store.UserFilePath,
            """{ "Review": { "Rounds": 2 }, "Runs": { "SomethingNew": 4 }, "Harnesses": { "SomethingNew": 7 }, "Board": { "Owner": "kept" } }""");
        await File.WriteAllTextAsync(
            store.ComputerFilePath,
            """{ "Computer": { "SomethingElse": true }, "Runs": { "AlsoNew": 9 } }""");

        await store.SaveAsync(new ToolSettings());

        var user = (await Read(folder, store.UserFilePath)).RootElement;
        var computer = (await Read(folder, store.ComputerFilePath)).RootElement;

        user.GetProperty("Review").GetProperty("Rounds").GetInt32().ShouldBe(2);
        user.GetProperty("Runs").GetProperty("SomethingNew").GetInt32().ShouldBe(4);
        user.GetProperty("Harnesses").GetProperty("SomethingNew").GetInt32().ShouldBe(7);
        user.GetProperty("Board").GetProperty("Owner").GetString().ShouldBe("kept");
        computer.GetProperty("Computer").GetProperty("SomethingElse").GetBoolean().ShouldBeTrue();
        computer.GetProperty("Runs").GetProperty("AlsoNew").GetInt32().ShouldBe(9);
    }

    [Fact]
    public async Task SaveAsync_ChatSection_Survives()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);

        await File.WriteAllTextAsync(
            store.UserFilePath,
            """{ "Chat": { "Agent": "claude", "Model": "sonnet" } }""");

        await store.SaveAsync(new ToolSettings { Chat = new ChatOptions { Agent = "claude", Model = "sonnet" } });

        var chat = (await Read(folder, store.UserFilePath)).RootElement.GetProperty("Chat");

        chat.GetProperty("Agent").GetString().ShouldBe("claude");
        chat.GetProperty("Model").GetString().ShouldBe("sonnet");
    }

    [Fact]
    public async Task SaveAsync_UserFileCannotBeParsed_RefusesAndWritesNeitherFile()
    {
        using var folder = new TempFolder();
        var store = NewStore(folder);
        const string broken = """{ "RunProfiles": { "Fast": { """;

        await File.WriteAllTextAsync(store.UserFilePath, broken);

        var refused = await Should.ThrowAsync<SettingsWriteException>(() => store.SaveAsync(new ToolSettings()));

        refused.FilePath.ShouldBe(store.UserFilePath);
        (await File.ReadAllTextAsync(store.UserFilePath)).ShouldBe(broken);
        File.Exists(store.ComputerFilePath).ShouldBeFalse();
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
        read.Judge.TimeLimitMinutes.ShouldBe(15);
    }

    [Fact]
    public void Read_TheMonitorsInForce_GivesTheirValues()
    {
        using var folder = new TempFolder();
        var computer = new FixedOptions<ComputerOptions>(
            new ComputerOptions { Name = "laptop", HomeRepositories = ["C:/one"] });

        var read = NewStore(
            folder,
            runs: new FixedOptions<RunOptions>(new RunOptions { ReleaseEndedRunsAfterDays = 30 }),
            computer: computer).Read();

        read.Computer.Name.ShouldBe("laptop");
        read.Computer.HomeRepositories.ShouldBe(["C:/one"]);
        read.Runs.ReleaseEndedRunsAfterDays.ShouldBe(30);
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
        FixedOptions<HarnessOptions>? harnesses = null,
        FixedOptions<ComputerOptions>? computer = null,
        FixedOptions<ChatOptions>? chat = null) =>
        new(
            runs ?? new FixedOptions<RunOptions>(new RunOptions()),
            judge ?? new FixedOptions<JudgeOptions>(new JudgeOptions()),
            harnesses ?? new FixedOptions<HarnessOptions>(new HarnessOptions()),
            computer ?? new FixedOptions<ComputerOptions>(new ComputerOptions()),
            UserFolder.Resolve(folder.Path),
            NullLogger<SettingsStore>.Instance,
            chat ?? new FixedOptions<ChatOptions>(new ChatOptions()));

    private static async Task<JsonDocument> Read(TempFolder folder, string path)
    {
        File.Exists(path).ShouldBeTrue($"{path} was not written under {folder.Path}.");

        return JsonDocument.Parse(await File.ReadAllTextAsync(path));
    }
}
