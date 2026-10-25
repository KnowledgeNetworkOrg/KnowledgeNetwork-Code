using System.Text.Json;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Settings;
using KnowledgeNetwork.Orchestration.Startup;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Settings;

/// <summary>The one start that moves today's settings file into the new files, and its panel.</summary>
public sealed class FirstStartMoveTests
{
    [Fact]
    public void RunOnce_NoComputerFileAndAnOldFile_WritesTheComputerFile()
    {
        using var folder = new TempFolder();
        var (data, user) = Folders(folder);
        Old(data, """{ "Runs": { "RunsAtOnce": 2 } }""");

        FirstStartMove.RunOnce(data, user);

        var computer = Read(user.ComputerFile).RootElement;

        computer.GetProperty("Computer").GetProperty("Name").GetString().ShouldBe(Environment.MachineName);
        computer.GetProperty("Computer").GetProperty("HomeRepositories").GetArrayLength().ShouldBe(0);
        computer.GetProperty("Runs").GetProperty("RunsAtOnce").GetInt32().ShouldBe(2);
    }

    [Fact]
    public void RunOnce_NoOldFile_WritesNothing()
    {
        using var folder = new TempFolder();
        var (data, user) = Folders(folder);

        FirstStartMove.RunOnce(data, user);

        Directory.Exists(user.Path).ShouldBeFalse();
    }

    [Fact]
    public void RunOnce_LevelDiffersFromTheDefault_GoesToTheUserFile()
    {
        using var folder = new TempFolder();
        var (data, user) = Folders(folder);
        Old(data, """{ "Runs": { "Level": "Strict" } }""");

        FirstStartMove.RunOnce(data, user);

        Read(user.SettingsFile).RootElement.GetProperty("Runs").GetProperty("Level").GetString()
            .ShouldBe(ReviewLevels.StrictName);
    }

    [Fact]
    public void RunOnce_ReviewRoundsEqualToTheDefault_IsNotWritten()
    {
        using var folder = new TempFolder();
        var (data, user) = Folders(folder);
        var shipped = new RunOptions();
        Old(data, $$"""{ "Runs": { "ReviewRounds": {{shipped.ReviewRounds}} } }""");

        FirstStartMove.RunOnce(data, user);

        var root = Read(user.SettingsFile).RootElement;

        root.TryGetProperty("Runs", out var runs).ShouldBeFalse();
        if (root.TryGetProperty("Runs", out runs))
        {
            runs.TryGetProperty("ReviewRounds", out _).ShouldBeFalse();
        }
    }

    [Fact]
    public void RunOnce_JudgeWithOnlyItsModelChanged_WritesAllThree()
    {
        using var folder = new TempFolder();
        var (data, user) = Folders(folder);
        Old(data, """{ "Judge": { "Agent": "opencode", "Model": "other", "Effort": "" } }""");

        FirstStartMove.RunOnce(data, user);

        var judge = Read(user.SettingsFile).RootElement.GetProperty("Judge");

        judge.GetProperty("Agent").GetString().ShouldBe("opencode");
        judge.GetProperty("Model").GetString().ShouldBe("other");
        judge.GetProperty("Effort").GetString().ShouldBe("");
    }

    [Fact]
    public void RunOnce_JudgeEqualToTheShippedDefault_IsNotWritten()
    {
        using var folder = new TempFolder();
        var (data, user) = Folders(folder);
        var shipped = new JudgeOptions();
        Old(
            data,
            $$"""{ "Judge": { "Agent": "{{shipped.Agent}}", "Model": "{{shipped.Model}}", "Effort": "" } }""");

        FirstStartMove.RunOnce(data, user);

        Read(user.SettingsFile).RootElement.TryGetProperty("Judge", out _).ShouldBeFalse();
    }

    [Fact]
    public void RunOnce_BlankJudgeAgent_IsWrittenAsOff()
    {
        using var folder = new TempFolder();
        var (data, user) = Folders(folder);
        Old(data, """{ "Judge": { "Agent": "" } }""");

        FirstStartMove.RunOnce(data, user);

        Read(user.SettingsFile).RootElement.GetProperty("Judge").GetProperty("Agent").GetString()
            .ShouldBe("off");
    }

    [Fact]
    public void RunOnce_ExistingUserValue_IsKept()
    {
        using var folder = new TempFolder();
        var (data, user) = Folders(folder);
        Old(data, """{ "Runs": { "ReviewRounds": 2 } }""");
        Directory.CreateDirectory(user.Path);
        File.WriteAllText(user.SettingsFile, """{ "Runs": { "ReviewRounds": 9 } }""");

        FirstStartMove.RunOnce(data, user);

        Read(user.SettingsFile).RootElement.GetProperty("Runs").GetProperty("ReviewRounds").GetInt32()
            .ShouldBe(9);
    }

    [Fact]
    public void RunOnce_UserFileThatDoesNotParse_IsLeftAsItIsAndNothingIsMoved()
    {
        using var folder = new TempFolder();
        var (data, user) = Folders(folder);
        Old(data, """{ "Runs": { "ReviewRounds": 2 } }""");
        Directory.CreateDirectory(user.Path);
        const string broken = """{ "HomeRepository": "C:\\code" """;
        File.WriteAllText(user.SettingsFile, broken);

        Should.Throw<IOException>(() => FirstStartMove.RunOnce(data, user));

        File.ReadAllText(user.SettingsFile).ShouldBe(broken);
        File.Exists(user.ComputerFile).ShouldBeFalse();
    }

    [Fact]
    public void RunOnce_ComputerFilePresent_WritesNothing()
    {
        using var folder = new TempFolder();
        var (data, user) = Folders(folder);
        Old(data, """{ "Runs": { "ReviewRounds": 2 } }""");
        Directory.CreateDirectory(user.Path);
        File.WriteAllText(user.ComputerFile, """{ "Computer": { "Name": "already" } }""");

        FirstStartMove.RunOnce(data, user);

        Read(user.ComputerFile).RootElement.GetProperty("Computer").GetProperty("Name").GetString()
            .ShouldBe("already");
        File.Exists(user.SettingsFile).ShouldBeFalse();
    }

    [Fact]
    public void Panel_OldFileWithBoards_GivesOneEntryPerBoardStillToCommit()
    {
        using var folder = new TempFolder();
        var (data, _) = Folders(folder);
        Old(
            data,
            """
            {
              "Boards": [
                { "Board": { "Owner": "a", "ProjectNumber": 2 }, "StatusMapping": { "RunStarted": "A" } },
                { "Board": { "Owner": "b", "ProjectNumber": 3 }, "StatusMapping": {} }
              ]
            }
            """);

        var panel = NewPanel(data);

        panel.Count.ShouldBe(2);
        panel[0].Board.ShouldBe("a #2");
        panel[0].SettingsText.ShouldContain("\"RunStarted\": \"A\"");
        panel[1].Board.ShouldBe("b #3");
    }

    [Fact]
    public void Panel_OldFileWithOnlyBoard_GivesOneEntry()
    {
        using var folder = new TempFolder();
        var (data, _) = Folders(folder);
        Old(data, """{ "Board": { "Owner": "a", "ProjectNumber": 2 }, "StatusMapping": {} }""");

        var only = NewPanel(data).ShouldHaveSingleItem();

        only.Board.ShouldBe("a #2");
        only.ProjectPath.ShouldBeNull();
        only.Advice.ShouldBe(
            "Add the checkout of the repository that should hold this board, then commit this file there.");
    }

    [Fact]
    public void Panel_BoardAProjectAlreadyNames_LeavesThePanel()
    {
        using var folder = new TempFolder();
        var (data, _) = Folders(folder);
        Old(
            data,
            """
            {
              "Boards": [
                { "Board": { "Owner": "a", "ProjectNumber": 2 }, "StatusMapping": {} },
                { "Board": { "Owner": "b", "ProjectNumber": 3 }, "StatusMapping": {} }
              ]
            }
            """);

        var named = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("a", 2));
        var panel = new FirstStartMove(data, new FixedListedProjects(named)).Panel();

        panel.ShouldHaveSingleItem().Board.ShouldBe("b #3");
    }

    [Fact]
    public void Panel_BoardARefusingProjectNames_LeavesThePanel()
    {
        using var folder = new TempFolder();
        var (data, _) = Folders(folder);
        Old(
            data,
            """
            {
              "Boards": [
                { "Board": { "Owner": "a", "ProjectNumber": 2 }, "StatusMapping": {} },
                { "Board": { "Owner": "b", "ProjectNumber": 3 }, "StatusMapping": {} }
              ]
            }
            """);

        var refusing = new ListedProject
        {
            Path = @"C:\projects\a",
            SharedFile = "owner/name at gone: .kncode/settings.json",
            PersonalFile = @"C:\projects\.kncode\settings.local.json",
            Problem = "gone is not a branch of owner/name on GitHub. Pick another branch.",
            MissingBranch = "gone",
            EarlierBoard = new ProjectKey("a", 2),
        };

        var panel = new FirstStartMove(data, new FixedListedProjects(refusing)).Panel();

        panel.ShouldHaveSingleItem().Board.ShouldBe("b #3");
    }

    private static (DataFolder Data, UserFolder User) Folders(TempFolder folder) =>
        (DataFolder.Resolve(Path.Combine(folder.Path, "data")),
            UserFolder.Resolve(Path.Combine(folder.Path, "user")));

    private static void Old(DataFolder data, string json)
    {
        Directory.CreateDirectory(data.Path);
        File.WriteAllText(data.SettingsFile, json);
    }

    private static IReadOnlyList<OldBoardEntry> NewPanel(DataFolder data) =>
        new FirstStartMove(data, new FixedListedProjects()).Panel();

    private static JsonDocument Read(string file) =>
        JsonDocument.Parse(File.ReadAllText(file));
}
