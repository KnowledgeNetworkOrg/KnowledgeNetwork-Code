using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using KnowledgeNetworkCode.Orchestration.TestSupport.Files;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Settings;

public sealed class HowARunGoesMoveTests
{
    public static TheoryData<string, Action<JsonElement, JsonElement>> Values => new()
    {
        {
            """{ "Runs": { "Level": "Strict" } }""",
            (overrides, left) =>
            {
                overrides.GetProperty("Level").GetString().ShouldBe("Strict");
                left.GetProperty("Runs").TryGetProperty("Level", out _).ShouldBeFalse();
            }
        },
        {
            """{ "Runs": { "ReviewRounds": 7 } }""",
            (overrides, left) =>
            {
                overrides.GetProperty("ReviewRounds").GetInt32().ShouldBe(7);
                left.GetProperty("Runs").TryGetProperty("ReviewRounds", out _).ShouldBeFalse();
            }
        },
        {
            """{ "Runs": { "CheckFixes": 4 } }""",
            (overrides, left) =>
            {
                overrides.GetProperty("CheckFixes").GetInt32().ShouldBe(4);
                left.GetProperty("Runs").TryGetProperty("CheckFixes", out _).ShouldBeFalse();
            }
        },
        {
            """{ "Runs": { "ConflictRounds": 2 } }""",
            (overrides, left) =>
            {
                overrides.GetProperty("ConflictRounds").GetInt32().ShouldBe(2);
                left.GetProperty("Runs").TryGetProperty("ConflictRounds", out _).ShouldBeFalse();
            }
        },
        {
            """{ "Judge": { "Agent": "claude", "Model": "opus", "Effort": "high", "TimeLimitMinutes": 15 } }""",
            (overrides, left) =>
            {
                var judge = overrides.GetProperty("Judge");
                judge.GetProperty("Agent").GetString().ShouldBe("claude");
                judge.GetProperty("Model").GetString().ShouldBe("opus");
                judge.GetProperty("Effort").GetString().ShouldBe("high");
                left.GetProperty("Judge").TryGetProperty("Agent", out _).ShouldBeFalse();
                left.GetProperty("Judge").TryGetProperty("Model", out _).ShouldBeFalse();
                left.GetProperty("Judge").TryGetProperty("Effort", out _).ShouldBeFalse();
                left.GetProperty("Judge").GetProperty("TimeLimitMinutes").GetInt32().ShouldBe(15);
            }
        },
        {
            """{ "Judge": { "Agent": "off" } }""",
            (overrides, left) =>
            {
                overrides.GetProperty("Judge").GetProperty("Agent").GetString().ShouldBe("off");
                left.GetProperty("Judge").TryGetProperty("Agent", out _).ShouldBeFalse();
            }
        },
        {
            """{ "Judge": { "Model": "opus" } }""",
            (overrides, left) =>
            {
                var judge = overrides.GetProperty("Judge");
                judge.GetProperty("Agent").GetString().ShouldBe("opencode");
                judge.GetProperty("Model").GetString().ShouldBe("opus");
                left.GetProperty("Judge").TryGetProperty("Model", out _).ShouldBeFalse();
            }
        },
        {
            """{ "Judge": { "Effort": "high" } }""",
            (overrides, left) =>
            {
                var judge = overrides.GetProperty("Judge");
                judge.GetProperty("Agent").GetString().ShouldBe("opencode");
                judge.GetProperty("Effort").GetString().ShouldBe("high");
                left.GetProperty("Judge").TryGetProperty("Effort", out _).ShouldBeFalse();
            }
        },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void RunOnce_EachValue_ReachesEveryProjectsOverrideAndLeavesTheUserFile(
        string userJson, Action<JsonElement, JsonElement> check)
    {
        using var folder = new TempFolder();
        var user = UserFolder.Resolve(folder.Path);
        Directory.CreateDirectory(user.Path);
        File.WriteAllText(user.SettingsFile, userJson);

        var one = Project(folder, "one");
        var two = Project(folder, "two");

        Move(user, one, two).RunOnce();

        var left = JsonDocument.Parse(File.ReadAllText(user.SettingsFile)).RootElement;

        foreach (var project in new[] { one, two })
        {
            check(Overrides(project.PersonalFile), left);
        }
    }

    [Fact]
    public void RunOnce_AnOverrideAlreadySetsAValue_KeepsIt()
    {
        using var folder = new TempFolder();
        var user = UserFolder.Resolve(folder.Path);
        Directory.CreateDirectory(user.Path);
        File.WriteAllText(user.SettingsFile, """{ "Runs": { "Level": "Strict" } }""");

        var project = Project(folder, "one");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(project.PersonalFile)!);
        File.WriteAllText(project.PersonalFile, """{ "Overrides": { "Level": "Minimal" } }""");

        Move(user, project).RunOnce();

        Overrides(project.PersonalFile).GetProperty("Level").GetString().ShouldBe("Minimal");
        JsonDocument.Parse(File.ReadAllText(user.SettingsFile)).RootElement
            .GetProperty("Runs").TryGetProperty("Level", out _).ShouldBeFalse();
    }

    [Fact]
    public void RunOnce_APersonalFileWithOtherKeys_KeepsThemAll()
    {
        using var folder = new TempFolder();
        var user = UserFolder.Resolve(folder.Path);
        Directory.CreateDirectory(user.Path);
        File.WriteAllText(user.SettingsFile, """{ "Runs": { "Level": "Strict" } }""");

        var project = Project(folder, "one");
        File.WriteAllText(
            project.PersonalFile,
            """
            {
              "ActiveProfile": "mine",
              "SomethingElse": true,
              "Overrides": { "ReviewRounds": 5, "Unknown": 1 }
            }
            """);

        Move(user, project).RunOnce();

        var root = JsonDocument.Parse(File.ReadAllText(project.PersonalFile)).RootElement;
        var overrides = root.GetProperty("Overrides");

        overrides.GetProperty("Level").GetString().ShouldBe("Strict");
        overrides.GetProperty("ReviewRounds").GetInt32().ShouldBe(5);
        overrides.GetProperty("Unknown").GetInt32().ShouldBe(1);
        root.GetProperty("ActiveProfile").GetString().ShouldBe("mine");
        root.GetProperty("SomethingElse").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public void RunOnce_AFolderThatIsNotACheckout_IsLeftAloneAndKeepsTheValuesInTheUserFile()
    {
        using var folder = new TempFolder();
        var user = UserFolder.Resolve(folder.Path);
        Directory.CreateDirectory(user.Path);
        File.WriteAllText(user.SettingsFile, """{ "Runs": { "Level": "Strict" } }""");

        // Project() always makes .git, so this folder is made here without one.
        var path = System.IO.Path.Combine(folder.Path, "plain");
        Directory.CreateDirectory(path);

        Move(user, new ListedProject
        {
            Path = path,
            SharedFile = System.IO.Path.Combine(path, ".kncode", "settings.json"),
            PersonalFile = System.IO.Path.Combine(path, ".kncode", "settings.local.json"),
        }).RunOnce();

        Directory.EnumerateFileSystemEntries(path).ShouldBeEmpty();
        JsonDocument.Parse(File.ReadAllText(user.SettingsFile)).RootElement
            .GetProperty("Runs").GetProperty("Level").GetString().ShouldBe("Strict");
    }

    [Fact]
    public void RunOnce_AValueEqualToTheShippedDefault_IsNotWrittenButLeavesTheUserFile()
    {
        using var folder = new TempFolder();
        var user = UserFolder.Resolve(folder.Path);
        Directory.CreateDirectory(user.Path);
        File.WriteAllText(user.SettingsFile, """{ "Runs": { "Level": "Balanced" } }""");

        var project = Project(folder, "one");

        Move(user, project).RunOnce();

        Directory.Exists(System.IO.Path.GetDirectoryName(project.PersonalFile)).ShouldBeTrue();
        File.Exists(project.PersonalFile).ShouldBeFalse();
        JsonDocument.Parse(File.ReadAllText(user.SettingsFile)).RootElement
            .GetProperty("Runs").TryGetProperty("Level", out _).ShouldBeFalse();
    }

    [Fact]
    public void RunOnce_EveryCheckoutIsMissing_KeepsTheValuesInTheUserFile()
    {
        using var folder = new TempFolder();
        var user = UserFolder.Resolve(folder.Path);
        Directory.CreateDirectory(user.Path);
        File.WriteAllText(user.SettingsFile, """{ "Runs": { "Level": "Strict" } }""");

        Move(user, new ListedProject
        {
            Path = System.IO.Path.Combine(folder.Path, "gone"),
            SharedFile = "gone/.kncode/settings.json",
            PersonalFile = System.IO.Path.Combine(folder.Path, "gone", ".kncode", "settings.local.json"),
        }).RunOnce();

        JsonDocument.Parse(File.ReadAllText(user.SettingsFile)).RootElement
            .GetProperty("Runs").GetProperty("Level").GetString().ShouldBe("Strict");
    }

    [Fact]
    public void RunOnce_RunTwice_MovesNothingTheSecondTime()
    {
        using var folder = new TempFolder();
        var user = UserFolder.Resolve(folder.Path);
        Directory.CreateDirectory(user.Path);
        File.WriteAllText(user.SettingsFile, """{ "Runs": { "Level": "Strict" } }""");

        var project = Project(folder, "one");
        var move = Move(user, project);

        move.RunOnce();
        move.RunOnce();

        Overrides(project.PersonalFile).GetProperty("Level").GetString().ShouldBe("Strict");
    }

    [Fact]
    public void RunOnce_AProjectAddedAfterTheFirstStart_GetsNothing()
    {
        using var folder = new TempFolder();
        var user = UserFolder.Resolve(folder.Path);
        Directory.CreateDirectory(user.Path);
        File.WriteAllText(user.SettingsFile, """{ "Runs": { "Level": "Strict" } }""");

        var first = Project(folder, "one");

        Move(user, first).RunOnce();

        var second = Project(folder, "two");
        Move(user, first, second).RunOnce();

        File.Exists(second.PersonalFile).ShouldBeFalse();
        Overrides(first.PersonalFile).GetProperty("Level").GetString().ShouldBe("Strict");
    }

    private static HowARunGoesMove Move(UserFolder user, params ListedProject[] projects)
    {
        var listed = Substitute.For<IListedProjects>();
        listed.All.Returns(projects);

        return new HowARunGoesMove(listed, user, NullLogger<HowARunGoesMove>.Instance);
    }

    private static ListedProject Project(TempFolder folder, string name)
    {
        var path = System.IO.Path.Combine(folder.Path, name);
        Directory.CreateDirectory(System.IO.Path.Combine(path, ".git"));
        Directory.CreateDirectory(System.IO.Path.Combine(path, ".kncode"));

        return new ListedProject
        {
            Path = path,
            SharedFile = System.IO.Path.Combine(path, ".kncode", "settings.json"),
            PersonalFile = System.IO.Path.Combine(path, ".kncode", "settings.local.json"),
        };
    }

    private static JsonElement Overrides(string personalFile) =>
        JsonDocument.Parse(File.ReadAllText(personalFile)).RootElement.GetProperty("Overrides");
}
