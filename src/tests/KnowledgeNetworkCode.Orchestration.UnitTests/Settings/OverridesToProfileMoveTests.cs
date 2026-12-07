using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Settings;

/// <summary>The one-time move of each project's Overrides into the person's own run profiles.</summary>
public sealed class OverridesToProfileMoveTests
{
    [Fact]
    public async Task RunOnceAsync_ProjectWithOverrides_MakesAProfileAndRemovesThem()
    {
        using var folder = new TempFolder();
        var project = Checkout(
            folder,
            "home",
            personal: """
                {
                  "Overrides": { "Writer": { "Agent": "opencode", "Model": "big" }, "Level": "Strict" },
                  "Kept": 1
                }
                """);

        await Move(folder, [project], git: Remote("https://github.com/acme/KnowledgeNetwork-Code-dev.git"))
            .RunOnceAsync();

        using var user = ReadUser(folder);
        var made = user.RootElement.GetProperty("RunProfiles").GetProperty("KnowledgeNetwork-Code-dev");

        made.GetProperty("Writer").GetProperty("Agent").GetString().ShouldBe("opencode");
        made.GetProperty("Writer").GetProperty("Model").GetString().ShouldBe("big");
        made.GetProperty("Level").GetString().ShouldBe("Strict");

        using var personal = ReadPersonal(project);

        personal.RootElement.TryGetProperty("Overrides", out _).ShouldBeFalse();
        personal.RootElement.GetProperty("Kept").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task RunOnceAsync_CommittedProfileInUse_FillsTheRestFromIt()
    {
        using var folder = new TempFolder();
        var project = Checkout(
            folder,
            "home",
            shared: """{ "Board": { "Owner": "a", "ProjectNumber": 1 }, "DefaultProfile": "team" }""",
            personal: """{ "Overrides": { "Level": "Strict" } }""");
        Committed(
            project,
            "team",
            """{ "Level": "Minimal", "ReviewRounds": 3, "Writer": { "Agent": "claude", "Model": "opus" } }""");

        await Move(folder, [project]).RunOnceAsync();

        using var user = ReadUser(folder);
        var made = user.RootElement.GetProperty("RunProfiles").GetProperty("home");

        made.GetProperty("Level").GetString().ShouldBe("Strict");
        made.GetProperty("ReviewRounds").GetInt32().ShouldBe(3);
        made.GetProperty("Writer").GetProperty("Model").GetString().ShouldBe("opus");
    }

    [Fact]
    public async Task RunOnceAsync_ProfileInUseHasNoCopyInTheCheckout_StillMakesTheProfileAndWarns()
    {
        using var folder = new TempFolder();
        var project = Checkout(
            folder,
            "home",
            personal: """{ "ActiveProfile": "team", "Overrides": { "Level": "Strict" } }""");
        var log = new RecordingLogger<OverridesToProfileMove>();

        await Move(folder, [project], log).RunOnceAsync();

        using var user = ReadUser(folder);

        user.RootElement.GetProperty("RunProfiles").GetProperty("home").GetProperty("Level").GetString()
            .ShouldBe("Strict");
        log.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("team") && entry.Message.Contains("no copy"));
    }

    [Fact]
    public async Task RunOnceAsync_ValuesThatSetNothingOrAreUnknown_AreLeftOutAndTheRestCarried()
    {
        using var folder = new TempFolder();
        var project = Checkout(
            folder,
            "home",
            personal: """{ "Overrides": { "Level": "Loud", "ReviewRounds": null, "Unknown": 1, "Judge": { "Model": "x" } } }""");

        await Move(folder, [project]).RunOnceAsync();

        using var user = ReadUser(folder);
        var made = user.RootElement.GetProperty("RunProfiles").GetProperty("home");

        made.GetProperty("Level").GetString().ShouldBe("Loud");
        made.TryGetProperty("ReviewRounds", out _).ShouldBeFalse();
        made.TryGetProperty("Unknown", out _).ShouldBeFalse();
        made.TryGetProperty("Judge", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task RunOnceAsync_OneProfileMade_MarksItTheDefaultAndPinsNothing()
    {
        using var folder = new TempFolder();
        var project = Checkout(
            folder,
            "home",
            personal: """{ "ActiveProfile": "stale", "Overrides": { "Level": "Strict" } }""");

        await Move(folder, [project]).RunOnceAsync();

        using var user = ReadUser(folder);
        using var personal = ReadPersonal(project);

        user.RootElement.GetProperty("DefaultRunProfile").GetString().ShouldBe("home");
        personal.RootElement.TryGetProperty("ActiveProfile", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task RunOnceAsync_OneProfileMadeAndAnotherIsTheirDefault_PinsItToItsProject()
    {
        using var folder = new TempFolder();
        UserFile(folder, """{ "RunProfiles": { "Mine": {} }, "DefaultRunProfile": "Mine" }""");
        var project = Checkout(folder, "home", personal: """{ "Overrides": { "Level": "Strict" } }""");

        await Move(folder, [project]).RunOnceAsync();

        using var user = ReadUser(folder);
        using var personal = ReadPersonal(project);

        user.RootElement.GetProperty("DefaultRunProfile").GetString().ShouldBe("Mine");
        personal.RootElement.GetProperty("ActiveProfile").GetString().ShouldBe("home");
    }

    [Fact]
    public async Task RunOnceAsync_TwoProjectsDifferentOverrides_PicksEachForItsProject()
    {
        using var folder = new TempFolder();
        var one = Checkout(folder, "one", personal: """{ "Overrides": { "Level": "Strict" } }""");
        var two = Checkout(folder, "two", personal: """{ "Overrides": { "Level": "Minimal" } }""");

        await Move(folder, [one, two]).RunOnceAsync();

        using var user = ReadUser(folder);
        using var first = ReadPersonal(one);
        using var second = ReadPersonal(two);
        var profiles = user.RootElement.GetProperty("RunProfiles");

        profiles.GetProperty("one").GetProperty("Level").GetString().ShouldBe("Strict");
        profiles.GetProperty("two").GetProperty("Level").GetString().ShouldBe("Minimal");
        user.RootElement.TryGetProperty("DefaultRunProfile", out _).ShouldBeFalse();
        first.RootElement.GetProperty("ActiveProfile").GetString().ShouldBe("one");
        second.RootElement.GetProperty("ActiveProfile").GetString().ShouldBe("two");
    }

    [Fact]
    public async Task RunOnceAsync_TwoProjectsSameOverrides_ShareOneDefaultProfile()
    {
        using var folder = new TempFolder();
        var one = Checkout(folder, "one", personal: """{ "Overrides": { "Level": "Strict", "ReviewRounds": 2 } }""");
        var two = Checkout(folder, "two", personal: """{ "Overrides": { "reviewrounds": 2, "Level": "Strict" } }""");

        await Move(folder, [one, two]).RunOnceAsync();

        using var user = ReadUser(folder);
        using var first = ReadPersonal(one);
        using var second = ReadPersonal(two);

        user.RootElement.GetProperty("RunProfiles").EnumerateObject().Select(property => property.Name)
            .ShouldBe(["My settings"]);
        user.RootElement.GetProperty("DefaultRunProfile").GetString().ShouldBe("My settings");
        first.RootElement.TryGetProperty("ActiveProfile", out _).ShouldBeFalse();
        second.RootElement.TryGetProperty("ActiveProfile", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task RunOnceAsync_NameTakenWithOtherValues_AddsANumber()
    {
        using var folder = new TempFolder();
        UserFile(folder, """{ "RunProfiles": { "home": { "Level": "Minimal" } } }""");
        var project = Checkout(folder, "home", personal: """{ "Overrides": { "Level": "Strict" } }""");

        await Move(folder, [project]).RunOnceAsync();

        using var user = ReadUser(folder);
        var profiles = user.RootElement.GetProperty("RunProfiles");

        profiles.GetProperty("home").GetProperty("Level").GetString().ShouldBe("Minimal");
        profiles.GetProperty("home 2").GetProperty("Level").GetString().ShouldBe("Strict");
        user.RootElement.GetProperty("DefaultRunProfile").GetString().ShouldBe("home 2");
    }

    [Fact]
    public async Task RunOnceAsync_ProjectFolderNamedDefault_AddsANumber()
    {
        using var folder = new TempFolder();
        var project = Checkout(
            folder,
            "default",
            personal: """{ "Overrides": { "Level": "Strict" } }""");

        await Move(folder, [project]).RunOnceAsync();

        using var user = ReadUser(folder);

        user.RootElement.GetProperty("RunProfiles").EnumerateObject().Select(property => property.Name)
            .ShouldBe(["default 2"]);
    }

    [Fact]
    public async Task RunOnceAsync_RunTwice_MakesOneProfile()
    {
        using var folder = new TempFolder();
        var project = Checkout(folder, "home", personal: """{ "Overrides": { "Level": "Strict" } }""");
        var move = Move(folder, [project]);

        await move.RunOnceAsync();

        var afterFirst = File.ReadAllBytes(UserPath(folder));

        await move.RunOnceAsync();

        File.ReadAllBytes(UserPath(folder)).ShouldBe(afterFirst);

        using var user = ReadUser(folder);

        user.RootElement.GetProperty("RunProfiles").EnumerateObject().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task RunOnceAsync_AMoveInterruptedAfterTheUserFile_ReusesTheProfileItMade()
    {
        using var folder = new TempFolder();
        UserFile(
            folder,
            """{ "RunProfiles": { "home": { "Level": "Strict" } }, "DefaultRunProfile": "home" }""");
        var project = Checkout(folder, "home", personal: """{ "Overrides": { "Level": "Strict" } }""");

        await Move(folder, [project]).RunOnceAsync();

        using var user = ReadUser(folder);
        using var personal = ReadPersonal(project);

        user.RootElement.GetProperty("RunProfiles").EnumerateObject().ShouldHaveSingleItem();
        personal.RootElement.TryGetProperty("Overrides", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task RunOnceAsync_OneOfTwoSharingProjectsWasDone_ReusesTheSharedProfile()
    {
        using var folder = new TempFolder();
        UserFile(
            folder,
            """{ "RunProfiles": { "My settings": { "Level": "Strict" } }, "DefaultRunProfile": "My settings" }""");
        var project = Checkout(folder, "two", personal: """{ "Overrides": { "Level": "Strict" } }""");

        await Move(folder, [project]).RunOnceAsync();

        using var user = ReadUser(folder);
        using var personal = ReadPersonal(project);

        user.RootElement.GetProperty("RunProfiles").EnumerateObject().ShouldHaveSingleItem();
        user.RootElement.GetProperty("DefaultRunProfile").GetString().ShouldBe("My settings");
        personal.RootElement.TryGetProperty("Overrides", out _).ShouldBeFalse();
        personal.RootElement.TryGetProperty("ActiveProfile", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task RunOnceAsync_ProjectNamesTheDefaultProfile_DoesNotWarnOfAMissingCopy()
    {
        using var folder = new TempFolder();
        var project = Checkout(
            folder,
            "home",
            personal: """{ "ActiveProfile": "default", "Overrides": { "Level": "Strict" } }""");
        var log = new RecordingLogger<OverridesToProfileMove>();

        await Move(folder, [project], log).RunOnceAsync();

        log.Entries.ShouldNotContain(entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task RunOnceAsync_NoOverrides_ChangesNothing()
    {
        using var folder = new TempFolder();
        var withFile = Checkout(folder, "one", personal: """{ "ActiveProfile": "team" }""");
        var withoutFile = Checkout(folder, "two");
        var before = File.ReadAllBytes(PersonalPath(withFile));

        await Move(folder, [withFile, withoutFile]).RunOnceAsync();

        File.ReadAllBytes(PersonalPath(withFile)).ShouldBe(before);
        File.Exists(PersonalPath(withoutFile)).ShouldBeFalse();
        File.Exists(UserPath(folder)).ShouldBeFalse();
    }

    [Fact]
    public async Task RunOnceAsync_ProjectPickedATeamProfile_DropsThePickWhenTheNewOneIsTheDefault()
    {
        using var folder = new TempFolder();
        var project = Checkout(
            folder,
            "home",
            personal: """{ "ActiveProfile": "team", "Overrides": { "Level": "Strict" } }""");
        Committed(project, "team", """{ "Level": "Minimal", "CheckFixes": 4 }""");

        await Move(folder, [project]).RunOnceAsync();

        using var user = ReadUser(folder);
        using var personal = ReadPersonal(project);
        var made = user.RootElement.GetProperty("RunProfiles").GetProperty("home");

        made.GetProperty("Level").GetString().ShouldBe("Strict");
        made.GetProperty("CheckFixes").GetInt32().ShouldBe(4);
        user.RootElement.GetProperty("DefaultRunProfile").GetString().ShouldBe("home");
        personal.RootElement.TryGetProperty("ActiveProfile", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task RunOnceAsync_EmptyOverrides_RemovesTheKeyAndMakesNoProfile()
    {
        using var folder = new TempFolder();
        var empty = Checkout(folder, "one", personal: """{ "ActiveProfile": "team", "Overrides": {} }""");
        var nothing = Checkout(folder, "two", personal: """{ "Overrides": null }""");

        await Move(folder, [empty, nothing]).RunOnceAsync();

        using var first = ReadPersonal(empty);
        using var second = ReadPersonal(nothing);

        first.RootElement.TryGetProperty("Overrides", out _).ShouldBeFalse();
        first.RootElement.GetProperty("ActiveProfile").GetString().ShouldBe("team");
        second.RootElement.TryGetProperty("Overrides", out _).ShouldBeFalse();
        File.Exists(UserPath(folder)).ShouldBeFalse();
    }

    [Fact]
    public async Task RunOnceAsync_OverridesThatAreNotAnObject_AreLeftAsTheyAre()
    {
        using var folder = new TempFolder();
        var project = Checkout(folder, "home", personal: """{ "Overrides": [1] }""");
        var before = File.ReadAllBytes(PersonalPath(project));

        await Move(folder, [project]).RunOnceAsync();

        File.ReadAllBytes(PersonalPath(project)).ShouldBe(before);
        File.Exists(UserPath(folder)).ShouldBeFalse();
    }

    [Fact]
    public async Task RunOnceAsync_TheUserFileCannotBeRead_LeavesEveryPersonalFileAsItWas()
    {
        using var folder = new TempFolder();
        UserFile(folder, "{ not json");
        var project = Checkout(folder, "home", personal: """{ "Overrides": { "Level": "Strict" } }""");
        var before = File.ReadAllBytes(PersonalPath(project));
        var userBefore = File.ReadAllBytes(UserPath(folder));
        var log = new RecordingLogger<OverridesToProfileMove>();

        await Move(folder, [project], log).RunOnceAsync();

        File.ReadAllBytes(PersonalPath(project)).ShouldBe(before);
        File.ReadAllBytes(UserPath(folder)).ShouldBe(userBefore);
        log.Entries.ShouldContain(entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task RunOnceAsync_AProjectThatIsNotACheckout_IsSkipped()
    {
        using var folder = new TempFolder();
        var missing = Path.Combine(folder.Path, "gone");
        var project = Checkout(folder, "home", personal: """{ "Overrides": { "Level": "Strict" } }""");

        await Move(folder, [missing, project]).RunOnceAsync();

        using var user = ReadUser(folder);

        user.RootElement.GetProperty("RunProfiles").EnumerateObject().ShouldHaveSingleItem();
    }

    private static OverridesToProfileMove Move(
        TempFolder folder,
        string[] checkouts,
        ILogger<OverridesToProfileMove>? log = null,
        IGitRunner? git = null)
    {
        var user = User(folder);
        Directory.CreateDirectory(user.Path);

        var listed = new ListedProjects(
            new FixedOptions<ComputerOptions>(new ComputerOptions { HomeRepositories = [.. checkouts] }),
            new FixedOptions<HomeRepositoryOptions>(new HomeRepositoryOptions()),
            user,
            git ?? Remote(null),
            SharedFileCopiesBuilder.Refusing(folder),
            Path.Combine(folder.Path, "no-clone"));

        return new OverridesToProfileMove(
            listed,
            user,
            log ?? new RecordingLogger<OverridesToProfileMove>());
    }

    private static UserFolder User(TempFolder folder) => UserFolder.Resolve(Path.Combine(folder.Path, "user"));

    private static string UserPath(TempFolder folder) => User(folder).SettingsFile;

    private static void UserFile(TempFolder folder, string json)
    {
        Directory.CreateDirectory(User(folder).Path);
        File.WriteAllText(UserPath(folder), json);
    }

    private static JsonDocument ReadUser(TempFolder folder) => JsonDocument.Parse(File.ReadAllText(UserPath(folder)));

    private static JsonDocument ReadPersonal(string checkout) =>
        JsonDocument.Parse(File.ReadAllText(PersonalPath(checkout)));

    private static string Checkout(TempFolder folder, string name, string? shared = null, string? personal = null)
    {
        var path = Path.Combine(folder.Path, name);

        Directory.CreateDirectory(Path.Combine(path, ".git"));
        Directory.CreateDirectory(Path.Combine(path, ".kncode"));
        File.WriteAllText(
            Path.Combine(path, ".kncode", "settings.json"),
            shared ?? $$"""{ "Board": { "Owner": "{{name}}", "ProjectNumber": 1 }, "StatusMapping": {} }""");

        if (personal is not null)
        {
            File.WriteAllText(PersonalPath(path), personal);
        }

        return path;
    }

    private static void Committed(string checkout, string name, string json)
    {
        var folder = Path.Combine(checkout, ".kncode", "profiles", name);

        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "profile.json"), json);
    }

    private static string PersonalPath(string checkout) =>
        Path.Combine(checkout, ".kncode", "settings.local.json");

    private static IGitRunner Remote(string? origin) => new ScriptedGit(origin);

    private sealed class ScriptedGit(string? origin) : IGitRunner
    {
        public Task<ProcessResult> RunAsync(
            string workingDirectory,
            IReadOnlyList<string> args,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) =>
            TryRunAsync(workingDirectory, args, timeout, cancellationToken);

        public Task<ProcessResult> TryRunAsync(
            string workingDirectory,
            IReadOnlyList<string> args,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(origin is null ? new ProcessResult(1, "", "") : new ProcessResult(0, origin, ""));
    }
}
