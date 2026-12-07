using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;
using KnowledgeNetworkCode.Orchestration.TestSupport.Files;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Profiles;

public sealed class HowARunGoesSourceTests
{
    private const string Team = """{ "Writer": { "Agent": "claude", "Model": "opus" }, "Level": "Strict" }""";
    private const string PersonalFile = "C:/one/.kncode/settings.local.json";
    private const string UserFile = "C:/user/.kncode/settings.json";

    [Fact]
    public async Task FindAsync_ABoardNoProjectNames_Refuses()
    {
        using var folder = new TempFolder();
        var source = Source(Listed([Project(folder, "one", "acme", 1)]));

        var refused = await Should.ThrowAsync<ArgumentException>(
            () => source.FindAsync("acme/shop", "acme", 2, null));

        refused.Message.ShouldBe(
            "This card's board, acme #2, belongs to no listed project, so the tool has no profile for it. "
            + "Add its home repository in Settings.");
    }

    [Fact]
    public async Task FindAsync_NoBoardAndTwoProjects_Refuses()
    {
        using var folder = new TempFolder();
        var source = Source(Listed(
            [Project(folder, "one", "acme", 1), Project(folder, "two", "beta", 2)]));

        var refused = await Should.ThrowAsync<ArgumentException>(
            () => source.FindAsync("acme/shop", null, null, null));

        refused.Message.ShouldBe(
            "This computer lists more than one project, so the start must say which board the card is on.");
    }

    [Fact]
    public async Task FindAsync_TheSecondProjectsBoard_UsesTheSecondProjectsActiveProfile()
    {
        using var folder = new TempFolder();
        var first = Project(folder, "one", "acme", 1) with { ActiveProfile = "mine" };
        var second = Project(folder, "two", "beta", 2) with { ActiveProfile = "other" };

        var source = Source(
            Listed([first, second]),
            own: Own(("mine", """{ "Level": "Minimal" }"""), ("other", """{ "Level": "Strict" }""")));

        var found = await source.FindAsync("beta/shop", "beta", 2, null);

        found.Profile.Used.Name.ShouldBe("other");
        found.Profile.Values.Level.ShouldBe("Strict");
        found.PersonalFile.ShouldBe(second.PersonalFile);
    }

    [Fact]
    public async Task FindAsync_TheBoardOwnerInAnotherCase_FindsItsProject()
    {
        // Both boards are number 2, so only the owner tells them apart.
        using var folder = new TempFolder();
        var first = Project(folder, "one", "acme", 2);
        var second = Project(folder, "two", "beta", 2);

        var found = await Source(Listed([first, second])).FindAsync("beta/shop", "BETA", 2, null);

        found.PersonalFile.ShouldBe(second.PersonalFile);
    }

    [Fact]
    public async Task FindAsync_AnUnreadablePersonalFile_Refuses()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with
        {
            OverridesProblem = "PROBLEM",
        };

        var source = Source(Listed([project]));

        var refused = await Should.ThrowAsync<ArgumentException>(
            () => source.FindAsync("acme/shop", "acme", 1, null));

        refused.Message.ShouldBe("PROBLEM");
    }

    [Fact]
    public async Task FindAsync_ABadValue_RefusesNamingWhereItCameFrom()
    {
        // A zero limit is refused by nothing else on the way to a run, so only this check can.
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with
        {
            ActiveProfile = "team",
            PersonalFile = PersonalFile,
        };
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");
        ServeProfile(files, "acme/shop", "c1", "team", """{ "ReviewRounds": 0 }""");

        var refused = await Should.ThrowAsync<ArgumentException>(
            () => Source(Listed([project]), files).FindAsync("acme/shop", "acme", 1, null));

        refused.Message.ShouldBe(
            "ReviewRounds must be a whole number of 1 or more. (from the profile 'team' in acme/shop at c1)");
    }

    [Fact]
    public async Task FindAsync_OwnProfileWithABadValue_Refuses()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { ActiveProfile = "mine" };

        var refused = await Should.ThrowAsync<ArgumentException>(
            () => Source(Listed([project]), own: Own(("mine", """{ "CheckFixes": 0 }""")))
                .FindAsync("acme/shop", "acme", 1, null));

        refused.Message.ShouldBe(
            "CheckFixes must be a whole number of 1 or more. (from your own profile 'mine' in " + UserFile + ")");
    }

    [Fact]
    public async Task FindAsync_BothRepositoriesHaveTheProfile_TakesTheCardsRepository()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { ActiveProfile = "team" };
        var files = Files();
        ServeHead(files, "acme/card", null, "card1");
        ServeProfile(files, "acme/card", "card1", "team", Team);
        ServeHead(files, "acme/home", null, "home1");
        ServeProfile(files, "acme/home", "home1", "team", """{ "Level": "Minimal" }""");

        var found = await Source(Listed([project], _ => new ProjectRepository("acme/home", null)), files)
            .FindAsync("acme/card", "acme", 1, null);

        found.Profile.Used.Repository.ShouldBe("acme/card");
        found.Profile.Used.Commit.ShouldBe("card1");
    }

    [Fact]
    public async Task FindAsync_CardRepositoryIsTheHome_ReadsItOnceAtThePickedBranch()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { Branch = "release", ActiveProfile = "team" };
        var files = Files();
        ServeHead(files, "acme/shop", "release", "release1");
        ServeProfile(files, "acme/shop", "release1", "team", Team);

        await Source(Listed([project], _ => new ProjectRepository("acme/shop", null)), files)
            .FindAsync("ACME/SHOP", "acme", 1, null);

        await files.Received(1).HeadAsync("acme/shop", "release", Arg.Any<CancellationToken>());

        files.ShouldHaveReceivedNoCallsBut(
            nameof(IRepositoryFiles.HeadAsync),
            nameof(IRepositoryFiles.FolderAsync),
            nameof(IRepositoryFiles.FileAsync));
    }

    [Fact]
    public async Task FindAsync_AProfileNotFound_FallsBackAndSaysWhichWasAskedFor()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { DefaultProfile = "team" };
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");

        var found = await Source(Listed([project], _ => new ProjectRepository("acme/home", null)), files)
            .FindAsync("acme/shop", "acme", 1, null);

        found.Profile.Used.Name.ShouldBe("default");
        found.Profile.Used.AskedFor.ShouldBe("team");
        found.Fallback.ShouldBe(
            "'team' was not found among your own profiles or in acme/shop or acme/home on GitHub, "
            + "so 'default' is used.");
    }

    [Fact]
    public async Task FindAsync_TheAskedProfileIsFound_SaysNoFallback()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { ActiveProfile = "team" };
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");
        ServeProfile(files, "acme/shop", "c1", "team", Team);

        var found = await Source(Listed([project]), files).FindAsync("acme/shop", "acme", 1, null);

        found.Profile.Used.Name.ShouldBe("team");
        found.Fallback.ShouldBeNull();
    }

    [Fact]
    public async Task FindAsync_BothNamesAreSet_TakesTheActiveProfile()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with
        {
            DefaultProfile = "team",
            ActiveProfile = "mine",
        };
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");
        ServeProfile(files, "acme/shop", "c1", "mine", Team);
        ServeProfile(files, "acme/shop", "c1", "team", """{ "Level": "Minimal" }""");

        var found = await Source(Listed([project], _ => new ProjectRepository(null, null)), files)
            .FindAsync("acme/shop", "acme", 1, null);

        found.Profile.Used.Name.ShouldBe("mine");
    }

    [Fact]
    public async Task FindAsync_NoKeyedProject_RefusesNothingAndReadsNoHome()
    {
        using var folder = new TempFolder();
        var listed = Listed([Project(folder, "one", "acme", 1, keyed: false)]);
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");
        ServeProfile(files, "acme/shop", "c1", "default", Team);

        var found = await Source(listed, files).FindAsync("acme/shop", null, null, null);

        found.Profile.Used.Repository.ShouldBe("acme/shop");
        found.Notice.ShouldBeNull();
        await listed.DidNotReceive()
            .RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FindAsync_OneKeyedProjectAndNoBoard_TakesThatProject()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { DefaultProfile = "team" };
        var files = Files();
        ServeHead(files, "acme/shop", null, "card1");
        ServeHead(files, "acme/home", null, "home1");
        ServeProfile(files, "acme/home", "home1", "team", Team);

        var found = await Source(Listed([project], _ => new ProjectRepository("acme/home", null)), files)
            .FindAsync("acme/shop", null, null, null);

        found.Profile.Used.Repository.ShouldBe("acme/home");
        found.PersonalFile.ShouldBe(project.PersonalFile);
    }

    [Fact]
    public async Task FindAsync_CardIsAnotherProjectsHome_ReadsThatRepositoryAtItsDefaultBranch()
    {
        using var folder = new TempFolder();
        var first = Project(folder, "one", "acme", 1);
        var second = Project(folder, "two", "beta", 2) with { Branch = "release", DefaultProfile = "team" };
        var files = Files();
        ServeHead(files, "acme/first", null, "first1");
        ServeProfile(files, "acme/first", "first1", "team", Team);
        ServeHead(files, "beta/second", "release", "second1");
        ServeProfile(files, "beta/second", "second1", "team", """{ "Level": "Minimal" }""");

        var found = await Source(
                Listed(
                    [first, second],
                    project => project == second
                        ? new ProjectRepository("beta/second", null)
                        : new ProjectRepository("acme/first", null)),
                files)
            .FindAsync("acme/first", "beta", 2, null);

        found.Profile.Used.Repository.ShouldBe("acme/first");
        await files.Received(1).HeadAsync("acme/first", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FindAsync_HomeHasNoGitHubRemote_SaysSoAndTheCardsProfileStillWins()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { ActiveProfile = "team" };
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");
        ServeProfile(files, "acme/shop", "c1", "team", Team);

        var found = await Source(
                Listed([project], _ => new ProjectRepository(null, "C:/one has no GitHub remote named origin, so its profiles cannot be read.")),
                files)
            .FindAsync("acme/shop", "acme", 1, null);

        found.Profile.Used.Name.ShouldBe("team");
        found.Notice.ShouldBe(
            "C:/one has no GitHub remote named origin, so its profiles cannot be read.");
    }

    [Fact]
    public async Task FindAsync_AHomeWithNoRepository_SkipsTheHomeStepWithoutASentence()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1);
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");

        var found = await Source(Listed([project], _ => new ProjectRepository(null, null)), files)
            .FindAsync("acme/shop", "acme", 1, null);

        found.Profile.Used.Name.ShouldBe("default");
        found.Notice.ShouldBeNull();
    }

    [Fact]
    public async Task FindAsync_ThePickedBranchIsMissing_RefusesWithTheBoardsSentence()
    {
        using var folder = new TempFolder();
        const string sentence = "gone is not a branch of acme/shop on GitHub. Pick another branch.";

        var project = Project(folder, "one", "acme", 1, keyed: false) with
        {
            MissingBranch = "gone",
            EarlierBoard = new ProjectKey("acme", 1),
            Problem = sentence,
        };

        var source = Source(Listed([project]));

        var refused = await Should.ThrowAsync<ArgumentException>(
            () => source.FindAsync("acme/shop", "acme", 1, null));

        refused.Message.ShouldBe(sentence);
    }

    [Fact]
    public async Task FindAsync_OwnDefaultAndNoActiveProfile_UsesTheOwnDefault()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { DefaultProfile = "team" };
        var files = Files();

        var found = await Source(Listed([project]), files, Own("mine", ("mine", """{ "Level": "Minimal" }""")))
            .FindAsync("acme/shop", "acme", 1, null);

        found.Profile.Used.ShouldBe(new ProfileUsed { Name = "mine", AskedFor = "mine", IsOwn = true });
        found.Profile.Values.Level.ShouldBe("Minimal");
        found.Fallback.ShouldBeNull();
        files.ShouldHaveReceivedNoCallsBut();
    }

    [Fact]
    public async Task FindAsync_ActiveProfileNamesATeamProfile_UsesTheTeamProfile()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { ActiveProfile = "team" };
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");
        ServeProfile(files, "acme/shop", "c1", "team", Team);

        var found = await Source(Listed([project]), files, Own("mine", ("mine", """{ "Level": "Minimal" }""")))
            .FindAsync("acme/shop", "acme", 1, null);

        found.Profile.Used.Name.ShouldBe("team");
        found.Profile.Used.IsOwn.ShouldBeFalse();
        found.Profile.Used.Repository.ShouldBe("acme/shop");
    }

    [Fact]
    public async Task FindAsync_ActiveProfileNamesAnOwnProfile_UsesItOverTheDefault()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { ActiveProfile = "quick" };

        var found = await Source(
                Listed([project]),
                own: Own(
                    "mine",
                    ("mine", """{ "Level": "Minimal" }"""),
                    ("quick", """{ "Level": "Strict" }""")))
            .FindAsync("acme/shop", "acme", 1, null);

        found.Profile.Used.Name.ShouldBe("quick");
        found.Profile.Used.IsOwn.ShouldBeTrue();
        found.Profile.Values.Level.ShouldBe("Strict");
    }

    [Fact]
    public async Task FindAsync_OwnAndTeamShareAName_UsesTheOwn()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { ActiveProfile = "team" };
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");
        ServeProfile(files, "acme/shop", "c1", "team", Team);

        var found = await Source(Listed([project]), files, Own(null, ("Team", """{ "Level": "Minimal" }""")))
            .FindAsync("acme/shop", "acme", 1, null);

        found.Profile.Used.Name.ShouldBe("Team");
        found.Profile.Used.IsOwn.ShouldBeTrue();
        found.Profile.Used.AskedFor.ShouldBe("team");
        found.Profile.Values.Level.ShouldBe("Minimal");
        found.Fallback.ShouldBeNull();
    }

    [Fact]
    public async Task FindAsync_StartNamesAProfile_UsesItOverEverything()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { ActiveProfile = "team", DefaultProfile = "team" };

        var found = await Source(
                Listed([project]),
                own: Own(
                    "mine",
                    ("mine", """{ "Level": "Minimal" }"""),
                    ("quick", """{ "Level": "Strict" }""")))
            .FindAsync("acme/shop", "acme", 1, "QUICK");

        found.Profile.Used.Name.ShouldBe("quick");
        found.Profile.Used.IsOwn.ShouldBeTrue();
        found.Fallback.ShouldBeNull();
    }

    [Fact]
    public async Task FindAsync_StartNamesATeamProfile_UsesItOverTheOwnDefault()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1);
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");
        ServeProfile(files, "acme/shop", "c1", "team", Team);

        var found = await Source(Listed([project]), files, Own("mine", ("mine", """{ "Level": "Minimal" }""")))
            .FindAsync("acme/shop", "acme", 1, "team");

        found.Profile.Used.Name.ShouldBe("team");
        found.Profile.Used.Repository.ShouldBe("acme/shop");
    }

    [Fact]
    public async Task FindAsync_StartNamesAMissingProfile_Refuses()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1);
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");

        var refused = await Should.ThrowAsync<ArgumentException>(
            () => Source(Listed([project]), files, Own("mine", ("mine", "{}")))
                .FindAsync("acme/shop", "acme", 1, "nope"));

        refused.Message.ShouldBe("No profile named 'nope' is yours or the team's.");
    }

    [Fact]
    public async Task FindAsync_PersonalFileStillHasOverrides_IgnoresThem()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1);
        await File.WriteAllTextAsync(project.PersonalFile, """{ "Overrides": { "Level": "Strict" } }""");

        var found = await Source(Listed([project])).FindAsync("acme/shop", "acme", 1, null);

        found.Profile.Used.Name.ShouldBe("default");
        found.Profile.Values.Level.ShouldBe(HowARunGoes.ShippedDefault.Level);
    }

    [Fact]
    public async Task FindAsync_ActiveProfileNamesNothingAndAnOwnDefault_FallsToTheOwnDefaultAndSaysSo()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { ActiveProfile = "gone" };
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");

        var found = await Source(Listed([project]), files, Own("mine", ("mine", """{ "Level": "Minimal" }""")))
            .FindAsync("acme/shop", "acme", 1, null);

        found.Profile.Used.Name.ShouldBe("mine");
        found.Profile.Used.AskedFor.ShouldBe("gone");
        found.Fallback.ShouldBe(
            "'gone' was not found among your own profiles or in acme/shop on GitHub, so 'mine' is used.");
    }

    [Fact]
    public async Task FindAsync_OwnDefaultNamesAMissingProfile_SkipsItWithANotice()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1);
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");

        var found = await Source(Listed([project]), files, Own("ghost", ("mine", "{}")))
            .FindAsync("acme/shop", "acme", 1, null);

        found.Profile.Used.Name.ShouldBe("default");
        found.Notice.ShouldBe("Your default run profile 'ghost' does not exist, so it is skipped.");
    }

    [Fact]
    public async Task FindAsync_TheUserFileCannotBeRead_Refuses()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1);
        const string problem = UserFile + " could not be read, so your run profiles cannot be used. Fix or remove it.";

        var refused = await Should.ThrowAsync<ArgumentException>(
            () => Source(Listed([project]), own: new OwnRunProfiles(UserFile, [], null, problem))
                .FindAsync("acme/shop", "acme", 1, null));

        refused.Message.ShouldBe(problem);
    }

    private static IListedProjects Listed(
        IReadOnlyList<ListedProject> projects,
        Func<ListedProject, ProjectRepository>? repository = null)
    {
        var listed = Substitute.For<IListedProjects>();
        listed.All.Returns(projects);
        listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(call => repository?.Invoke(call.Arg<ListedProject>()) ?? new ProjectRepository(null, null));

        return listed;
    }

    private static OwnRunProfiles Own(string? defaultName, params (string Name, string Json)[] profiles) =>
        new(
            UserFile,
            [.. profiles.Select(profile =>
            {
                var (values, unread) = HowARunGoes.Parse(profile.Json);

                return new OwnRunProfile(profile.Name, values, unread);
            })],
            defaultName,
            null);

    private static OwnRunProfiles Own(params (string Name, string Json)[] profiles) => Own(null, profiles);

    private static HowARunGoesSource Source(
        IListedProjects listed,
        IRepositoryFiles? files = null,
        OwnRunProfiles? own = null)
    {
        var store = Substitute.For<IRunProfileStore>();
        store.Read().Returns(own ?? new OwnRunProfiles(UserFile, [], null, null));

        var registry = Substitute.For<IAgentHarnessRegistry>();
        registry.Names.Returns(["claude", "opencode"]);
        registry.Supports(Arg.Any<string>()).Returns(true);

        return new HowARunGoesSource(
            listed,
            new ListedBoards(listed, new BoardOptions()),
            new ProfileLookup(files ?? Files()),
            store,
            registry);
    }

    private static IRepositoryFiles Files()
    {
        var files = Substitute.For<IRepositoryFiles>();
        files.HeadAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new RepositoryHead("main", "c1"));

        return files;
    }

    private static void ServeHead(IRepositoryFiles files, string repository, string? branch, string? commit) =>
        files.HeadAsync(repository, branch, Arg.Any<CancellationToken>())
            .Returns(new RepositoryHead(branch ?? "main", commit));

    private static void ServeProfile(
        IRepositoryFiles files,
        string repository,
        string commit,
        string name,
        string json,
        params (string Name, string Id)[] extras)
    {
        var path = $".kncode/profiles/{name}";
        var entries = new List<RepositoryFolderEntry>
        {
            new("profile.json", false, "profile-blob"),
        };
        entries.AddRange(extras.Select(extra => new RepositoryFolderEntry(extra.Name, false, extra.Id)));

        files.FolderAsync(repository, commit, path, Arg.Any<CancellationToken>()).Returns(entries);
        files.FileAsync(repository, commit, $"{path}/profile.json", Arg.Any<CancellationToken>())
            .Returns(new RepositoryFile(json, "profile-blob", false));
    }

    private static ListedProject Project(
        TempFolder folder,
        string name,
        string owner,
        int number,
        bool keyed = true)
    {
        var path = System.IO.Path.Combine(folder.Path, name);
        Directory.CreateDirectory(System.IO.Path.Combine(path, ".git"));
        Directory.CreateDirectory(System.IO.Path.Combine(path, ".kncode"));

        return new ListedProject
        {
            Path = path,
            SharedFile = System.IO.Path.Combine(path, ".kncode", "settings.json"),
            PersonalFile = System.IO.Path.Combine(path, ".kncode", "settings.local.json"),
            Entry = new BoardEntry
            {
                Board = new BoardOptions { Owner = owner, ProjectNumber = number },
                StatusMapping = new StatusMappingOptions(),
            },
            Key = keyed ? new ProjectKey(owner, number) : null,
        };
    }
}
