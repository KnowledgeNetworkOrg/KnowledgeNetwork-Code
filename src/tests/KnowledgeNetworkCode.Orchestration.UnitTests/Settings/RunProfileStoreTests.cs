using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Settings;

/// <summary>Keeping the person's own run profiles in the user file, and nothing else of it.</summary>
public sealed class RunProfileStoreTests
{
    [Fact]
    public async Task SaveProfileAsync_OtherKeysInTheFile_KeepsThemAll()
    {
        using var folder = new TempFolder();
        var file = UserFile(
            folder,
            """
            {
              "Runs": { "RunsAtOnce": 3 },
              "DefaultRunProfile": "Mine",
              "RunProfiles": { "Other": { "Level": "Strict" } },
              "SomethingElse": true
            }
            """);

        await Store(folder).SaveProfileAsync("Mine", new HowARunGoes { Level = "Strict", ReviewRounds = 2 });

        using var document = JsonDocument.Parse(File.ReadAllText(file));
        var root = document.RootElement;

        root.GetProperty("Runs").GetProperty("RunsAtOnce").GetInt32().ShouldBe(3);
        root.GetProperty("DefaultRunProfile").GetString().ShouldBe("Mine");
        root.GetProperty("SomethingElse").GetBoolean().ShouldBeTrue();
        root.GetProperty("RunProfiles").GetProperty("Other").GetProperty("Level").GetString().ShouldBe("Strict");
        root.GetProperty("RunProfiles").GetProperty("Mine").GetProperty("ReviewRounds").GetInt32().ShouldBe(2);
        File.Exists(file + ".writing").ShouldBeFalse();
    }

    [Fact]
    public async Task SaveProfileAsync_ANameThatIsThere_ReplacesItsValuesInTheSpellingTheFileUses()
    {
        using var folder = new TempFolder();
        var file = UserFile(folder, """{ "RunProfiles": { "Mine": { "Level": "Strict", "ReviewRounds": 5 } } }""");

        await Store(folder).SaveProfileAsync(" mine ", new HowARunGoes { CheckFixes = 3 });

        using var document = JsonDocument.Parse(File.ReadAllText(file));
        var profiles = document.RootElement.GetProperty("RunProfiles");

        profiles.EnumerateObject().Select(property => property.Name).ShouldBe(["Mine"]);
        profiles.GetProperty("Mine").TryGetProperty("Level", out _).ShouldBeFalse();
        profiles.GetProperty("Mine").GetProperty("CheckFixes").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task SaveProfileAsync_BadValue_RefusesAndKeepsTheFile()
    {
        using var folder = new TempFolder();
        var file = UserFile(folder, """{ "RunProfiles": { "Mine": { "Level": "Strict" } } }""");
        var before = File.ReadAllBytes(file);

        var refused = await Should.ThrowAsync<ArgumentException>(() =>
            Store(folder).SaveProfileAsync("Mine", new HowARunGoes { Level = "Loud" }));

        refused.Message.ShouldContain("'Loud'");
        File.ReadAllBytes(file).ShouldBe(before);
    }

    [Theory]
    [InlineData("default")]
    [InlineData("Default")]
    [InlineData(" DEFAULT ")]
    public async Task SaveProfileAsync_NamedDefault_Refuses(string name)
    {
        using var folder = new TempFolder();
        var store = Store(folder);

        var refused = await Should.ThrowAsync<ArgumentException>(() => store.SaveProfileAsync(name, new HowARunGoes()));

        refused.Message.ShouldBe("'default' is the shipped profile's name; pick another.");
        File.Exists(store.Read().File).ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("..")]
    public async Task SaveProfileAsync_ABadName_Refuses(string name)
    {
        using var folder = new TempFolder();

        await Should.ThrowAsync<ArgumentException>(() => Store(folder).SaveProfileAsync(name, new HowARunGoes()));
    }

    [Fact]
    public async Task SaveProfileAsync_ANameOverFortyCharacters_Refuses()
    {
        using var folder = new TempFolder();

        var refused = await Should.ThrowAsync<ArgumentException>(() =>
            Store(folder).SaveProfileAsync(new string('a', 41), new HowARunGoes()));

        refused.Message.ShouldBe("A profile's name can be 40 characters at most.");
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[1, 2]")]
    [InlineData("""{ "RunProfiles": [1] }""")]
    public async Task SaveProfileAsync_FileCannotBeParsed_RefusesAndKeepsTheFile(string text)
    {
        using var folder = new TempFolder();
        var file = UserFile(folder, text);
        var before = File.ReadAllBytes(file);

        var refused = await Should.ThrowAsync<ArgumentException>(() =>
            Store(folder).SaveProfileAsync("Mine", new HowARunGoes { Level = "Strict" }));

        refused.Message.ShouldBe($"{file} could not be read, so your run profiles cannot be used. Fix or remove it.");
        File.ReadAllBytes(file).ShouldBe(before);
    }

    [Fact]
    public async Task SaveProfileAsync_NoFileYet_MakesIt()
    {
        using var folder = new TempFolder();
        var store = Store(folder);

        await store.SaveProfileAsync(
            "Mine",
            new HowARunGoes { Writer = new RolePick { Agent = "claude", Model = "opus", Effort = "high" } });

        var own = store.Read();
        var profile = own.Profiles.ShouldHaveSingleItem();

        profile.Name.ShouldBe("Mine");
        var writer = profile.Values.Writer.ShouldNotBeNull();

        writer.Model.ShouldBe("opus");
        writer.Effort.ShouldBe("high");
        own.DefaultName.ShouldBeNull();
        own.Problem.ShouldBeNull();
    }

    [Fact]
    public void Read_FileCannotBeParsed_GivesTheProblemAndNoProfiles()
    {
        using var folder = new TempFolder();
        var file = UserFile(folder, "{ not json");

        var own = Store(folder).Read();

        own.Profiles.ShouldBeEmpty();
        own.Problem.ShouldBe($"{file} could not be read, so your run profiles cannot be used. Fix or remove it.");
    }

    [Fact]
    public void Read_ADefaultThatNamesNoProfile_HasNoDefaultProfile()
    {
        using var folder = new TempFolder();
        UserFile(folder, """{ "RunProfiles": { "Mine": {} }, "DefaultRunProfile": "Gone" }""");

        var own = Store(folder).Read();

        own.DefaultName.ShouldBe("Gone");
        own.Default.ShouldBeNull();
        own.Find("mine").ShouldNotBeNull().Name.ShouldBe("Mine");
    }

    [Fact]
    public async Task SaveProfileAsync_ManyAtOnceAndASettingsSave_DropsNoChange()
    {
        using var folder = new TempFolder();
        var user = User(folder);
        var store = Store(folder);
        var settings = new SettingsStore(
            new FixedOptions<RunOptions>(new RunOptions()),
            new FixedOptions<JudgeOptions>(new JudgeOptions()),
            new FixedOptions<HarnessOptions>(new HarnessOptions()),
            new FixedOptions<ComputerOptions>(new ComputerOptions()),
            user,
            NullLogger<SettingsStore>.Instance);
        var names = Enumerable.Range(1, 12).Select(number => $"profile {number}").ToList();

        await Task.WhenAll(
            names
                .Select(name => store.SaveProfileAsync(name, new HowARunGoes { ReviewRounds = 2 }))
                .Append(settings.SaveAsync(new ToolSettings { Runs = new RunOptions { SilenceNoteMinutes = 1 } })));

        using var document = JsonDocument.Parse(File.ReadAllText(user.SettingsFile));

        document.RootElement.GetProperty("RunProfiles").EnumerateObject().Select(property => property.Name)
            .ShouldBe(names, ignoreOrder: true);
        document.RootElement.GetProperty("Runs").GetProperty("SilenceNoteMinutes").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task RenameAsync_TheDefaultProfile_KeepsItTheDefault()
    {
        using var folder = new TempFolder();
        var file = UserFile(
            folder,
            """{ "RunProfiles": { "First": {}, "Mine": { "Level": "Strict" } }, "DefaultRunProfile": "mine" }""");

        await Store(folder).RenameAsync("Mine", "Fresh");

        using var document = JsonDocument.Parse(File.ReadAllText(file));
        var root = document.RootElement;

        root.GetProperty("DefaultRunProfile").GetString().ShouldBe("Fresh");
        root.GetProperty("RunProfiles").EnumerateObject().Select(property => property.Name)
            .ShouldBe(["First", "Fresh"]);
        root.GetProperty("RunProfiles").GetProperty("Fresh").GetProperty("Level").GetString().ShouldBe("Strict");
    }

    [Fact]
    public async Task RenameAsync_AProjectPicksIt_FollowsInThePersonalFile()
    {
        using var folder = new TempFolder();
        UserFile(folder, """{ "RunProfiles": { "Mine": {} } }""");
        var picking = Checkout(folder, "picking", "a", 1);
        var other = Checkout(folder, "other", "b", 2);
        Personal(picking, """{ "ActiveProfile": "MINE", "Kept": 1 }""");
        Personal(other, """{ "ActiveProfile": "Team" }""");

        await Store(folder, Listed(folder, picking, other)).RenameAsync("Mine", "Fresh");

        using var changed = JsonDocument.Parse(File.ReadAllText(PersonalPath(picking)));
        using var untouched = JsonDocument.Parse(File.ReadAllText(PersonalPath(other)));

        changed.RootElement.GetProperty("ActiveProfile").GetString().ShouldBe("Fresh");
        changed.RootElement.GetProperty("Kept").GetInt32().ShouldBe(1);
        untouched.RootElement.GetProperty("ActiveProfile").GetString().ShouldBe("Team");
    }

    [Fact]
    public async Task RenameAsync_OnlyTheCase_IsAllowed()
    {
        using var folder = new TempFolder();
        var store = Store(folder);

        UserFile(folder, """{ "RunProfiles": { "mine": { "Level": "Strict" } } }""");
        await store.RenameAsync("mine", "Mine");

        store.Read().Profiles.ShouldHaveSingleItem().Name.ShouldBe("Mine");
    }

    [Fact]
    public async Task RenameAsync_NameTakenIgnoringCase_Refuses()
    {
        using var folder = new TempFolder();
        var file = UserFile(folder, """{ "RunProfiles": { "Mine": {}, "Other": {} } }""");
        var before = File.ReadAllBytes(file);

        var refused = await Should.ThrowAsync<RunProfileNameTakenException>(() =>
            Store(folder).RenameAsync("Mine", "OTHER"));

        refused.Message.ShouldBe("You already have a run profile named 'OTHER'.");
        File.ReadAllBytes(file).ShouldBe(before);
    }

    [Fact]
    public async Task RenameAsync_AbsentProfile_Refuses()
    {
        using var folder = new TempFolder();
        UserFile(folder, """{ "RunProfiles": { "Mine": {} } }""");

        await Should.ThrowAsync<RunProfileMissingException>(() => Store(folder).RenameAsync("Nope", "Fresh"));
    }

    [Fact]
    public async Task DeleteAsync_TheDefaultProfile_ClearsTheDefault()
    {
        using var folder = new TempFolder();
        var file = UserFile(
            folder,
            """{ "RunProfiles": { "Mine": {}, "Other": {} }, "DefaultRunProfile": "Mine", "Kept": 1 }""");

        await Store(folder).DeleteAsync("mine");

        using var document = JsonDocument.Parse(File.ReadAllText(file));
        var root = document.RootElement;

        root.TryGetProperty("DefaultRunProfile", out _).ShouldBeFalse();
        root.GetProperty("RunProfiles").EnumerateObject().Select(property => property.Name).ShouldBe(["Other"]);
        root.GetProperty("Kept").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task DeleteAsync_AProjectPicksIt_ClearsThePick()
    {
        using var folder = new TempFolder();
        UserFile(folder, """{ "RunProfiles": { "Mine": {} } }""");
        var picking = Checkout(folder, "picking", "a", 1);
        var other = Checkout(folder, "other", "b", 2);
        Personal(picking, """{ "ActiveProfile": "Mine", "Kept": 1 }""");
        Personal(other, """{ "ActiveProfile": "Team" }""");

        await Store(folder, Listed(folder, picking, other)).DeleteAsync("Mine");

        using var changed = JsonDocument.Parse(File.ReadAllText(PersonalPath(picking)));
        using var untouched = JsonDocument.Parse(File.ReadAllText(PersonalPath(other)));

        changed.RootElement.TryGetProperty("ActiveProfile", out _).ShouldBeFalse();
        changed.RootElement.GetProperty("Kept").GetInt32().ShouldBe(1);
        untouched.RootElement.GetProperty("ActiveProfile").GetString().ShouldBe("Team");
    }

    [Fact]
    public async Task DeleteAsync_AProjectsTeamHasOneOfThatName_KeepsThePick()
    {
        using var folder = new TempFolder();
        UserFile(folder, """{ "RunProfiles": { "Mine": {} } }""");
        var picking = Checkout(folder, "picking", "a", 1);
        var other = Checkout(folder, "other", "b", 2);
        Personal(picking, """{ "ActiveProfile": "Mine" }""");
        Personal(other, """{ "ActiveProfile": "Mine" }""");

        await Store(folder, Listed(folder, picking, other)).DeleteAsync(
            "Mine",
            (project, _) => Task.FromResult(project.Key?.Owner == "a"));

        using var kept = JsonDocument.Parse(File.ReadAllText(PersonalPath(picking)));
        using var cleared = JsonDocument.Parse(File.ReadAllText(PersonalPath(other)));

        kept.RootElement.GetProperty("ActiveProfile").GetString().ShouldBe("Mine");
        cleared.RootElement.TryGetProperty("ActiveProfile", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task DeleteAsync_AbsentProfile_Refuses()
    {
        using var folder = new TempFolder();
        UserFile(folder, """{ "RunProfiles": { "Mine": {} } }""");

        await Should.ThrowAsync<RunProfileMissingException>(() => Store(folder).DeleteAsync("Nope"));
    }

    [Fact]
    public async Task SetDefaultAsync_AnOwnProfile_MarksItInTheSpellingTheFileUses()
    {
        using var folder = new TempFolder();
        var store = Store(folder);

        UserFile(folder, """{ "RunProfiles": { "Mine": {} } }""");
        await store.SetDefaultAsync(" mine ");

        store.Read().DefaultName.ShouldBe("Mine");
    }

    [Fact]
    public async Task SetDefaultAsync_NotOneOfTheirOwn_Refuses()
    {
        using var folder = new TempFolder();
        UserFile(folder, """{ "RunProfiles": { "Mine": {} } }""");

        var refused = await Should.ThrowAsync<ArgumentException>(() => Store(folder).SetDefaultAsync("Team"));

        refused.Message.ShouldBe("You have no run profile named 'Team'.");
    }

    [Fact]
    public async Task SetDefaultAsync_Null_ClearsIt()
    {
        using var folder = new TempFolder();
        var store = Store(folder);

        UserFile(folder, """{ "RunProfiles": { "Mine": {} }, "DefaultRunProfile": "Mine" }""");
        await store.SetDefaultAsync(null);

        store.Read().DefaultName.ShouldBeNull();
    }

    private static RunProfileStore Store(TempFolder folder, IListedProjects? projects = null)
    {
        var registry = Substitute.For<IAgentHarnessRegistry>();
        registry.Names.Returns(["claude", "opencode"]);

        return new RunProfileStore(
            User(folder),
            projects ?? Substitute.For<IListedProjects>(),
            registry,
            NullLogger<RunProfileStore>.Instance);
    }

    private static UserFolder User(TempFolder folder) => UserFolder.Resolve(Path.Combine(folder.Path, "user"));

    private static string UserFile(TempFolder folder, string json)
    {
        var user = User(folder);
        Directory.CreateDirectory(user.Path);
        File.WriteAllText(user.SettingsFile, json);

        return user.SettingsFile;
    }

    private static ListedProjects Listed(TempFolder folder, params string[] checkouts) =>
        new(
            new FixedOptions<ComputerOptions>(new ComputerOptions { HomeRepositories = [.. checkouts] }),
            new FixedOptions<HomeRepositoryOptions>(new HomeRepositoryOptions()),
            User(folder),
            new NoGit(),
            SharedFileCopiesBuilder.Refusing(folder),
            Path.Combine(folder.Path, "no-clone"));

    private static string Checkout(TempFolder folder, string name, string owner, int number)
    {
        var path = Path.Combine(folder.Path, name);

        Directory.CreateDirectory(Path.Combine(path, ".git"));
        Directory.CreateDirectory(Path.Combine(path, ".kncode"));
        File.WriteAllText(
            Path.Combine(path, ".kncode", "settings.json"),
            $$"""{ "Board": { "Owner": "{{owner}}", "ProjectNumber": {{number}} }, "StatusMapping": {} }""");

        return path;
    }

    private static void Personal(string checkout, string json) =>
        File.WriteAllText(PersonalPath(checkout), json);

    private static string PersonalPath(string checkout) =>
        Path.Combine(checkout, ".kncode", "settings.local.json");

    private sealed class NoGit : IGitRunner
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
            Task.FromResult(new ProcessResult(1, "", ""));
    }
}
