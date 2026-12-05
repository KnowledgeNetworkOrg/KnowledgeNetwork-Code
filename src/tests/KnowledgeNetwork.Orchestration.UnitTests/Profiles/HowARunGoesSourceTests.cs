using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Profiles;
using KnowledgeNetwork.Orchestration.Settings;
using KnowledgeNetwork.Orchestration.TestSupport.Fakes;
using KnowledgeNetwork.Orchestration.TestSupport.Files;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Profiles;

public sealed class HowARunGoesSourceTests
{
    private const string Team = """{ "Writer": { "Agent": "claude", "Model": "opus" }, "Level": "Strict" }""";
    private const string PersonalFile = "C:/one/.kncode/settings.local.json";

    [Fact]
    public async Task FindAsync_ABoardNoProjectNames_Refuses()
    {
        using var folder = new TempFolder();
        var source = Source(Listed([Project(folder, "one", "acme", 1)]));

        var refused = await Should.ThrowAsync<ArgumentException>(
            () => source.FindAsync("acme/shop", "acme", 2));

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
            () => source.FindAsync("acme/shop", null, null));

        refused.Message.ShouldBe(
            "This computer lists more than one project, so the start must say which board the card is on.");
    }

    [Fact]
    public async Task FindAsync_TheSecondProjectsBoard_UsesTheSecondProjectsOverride()
    {
        using var folder = new TempFolder();
        var first = Project(folder, "one", "acme", 1);
        var second = Project(folder, "two", "beta", 2) with
        {
            Overrides = HowARunGoes.Parse("""{ "Level": "Strict" }""").Value,
        };

        var source = Source(Listed([first, second]));

        var found = await source.FindAsync("beta/shop", "beta", 2);

        found.Overrides.Level.ShouldBe("Strict");
        found.PersonalFile.ShouldBe(second.PersonalFile);
    }

    [Fact]
    public async Task FindAsync_TheBoardOwnerInAnotherCase_FindsItsProject()
    {
        // Both boards are number 2, so only the owner tells them apart.
        using var folder = new TempFolder();
        var first = Project(folder, "one", "acme", 2);
        var second = Project(folder, "two", "beta", 2);

        var found = await Source(Listed([first, second])).FindAsync("beta/shop", "BETA", 2);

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
            () => source.FindAsync("acme/shop", "acme", 1));

        refused.Message.ShouldBe("PROBLEM");
    }

    [Theory]
    [InlineData(
        """{ "CheckFixes": 0 }""",
        Team,
        "CheckFixes must be a whole number of 1 or more. (from your own setting in " + PersonalFile + ")")]
    [InlineData(
        null,
        """{ "ReviewRounds": 0 }""",
        "ReviewRounds must be a whole number of 1 or more. (from the profile 'team' in acme/shop at c1)")]
    public async Task FindAsync_ABadValue_RefusesNamingWhereItCameFrom(
        string? overrides, string profile, string sentence)
    {
        // A zero limit is refused by nothing else on the way to a run, so only this check can.
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with
        {
            ActiveProfile = "team",
            Overrides = overrides is null ? null : HowARunGoes.Parse(overrides).Value,
            PersonalFile = PersonalFile,
        };
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");
        ServeProfile(files, "acme/shop", "c1", "team", profile);

        var refused = await Should.ThrowAsync<ArgumentException>(
            () => Source(Listed([project]), files).FindAsync("acme/shop", "acme", 1));

        refused.Message.ShouldBe(sentence);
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
            .FindAsync("acme/card", "acme", 1);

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
            .FindAsync("ACME/SHOP", "acme", 1);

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
            .FindAsync("acme/shop", "acme", 1);

        found.Profile.Used.Name.ShouldBe("default");
        found.Profile.Used.AskedFor.ShouldBe("team");
        found.Fallback.ShouldBe(
            "'team' was not found in acme/shop or acme/home on GitHub, so 'default' is used.");
    }

    [Fact]
    public async Task FindAsync_TheAskedProfileIsFound_SaysNoFallback()
    {
        using var folder = new TempFolder();
        var project = Project(folder, "one", "acme", 1) with { ActiveProfile = "team" };
        var files = Files();
        ServeHead(files, "acme/shop", null, "c1");
        ServeProfile(files, "acme/shop", "c1", "team", Team);

        var found = await Source(Listed([project]), files).FindAsync("acme/shop", "acme", 1);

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
            .FindAsync("acme/shop", "acme", 1);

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

        var found = await Source(listed, files).FindAsync("acme/shop", null, null);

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
            .FindAsync("acme/shop", null, null);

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
            .FindAsync("acme/first", "beta", 2);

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
            .FindAsync("acme/shop", "acme", 1);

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
            .FindAsync("acme/shop", "acme", 1);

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
            () => source.FindAsync("acme/shop", "acme", 1));

        refused.Message.ShouldBe(sentence);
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

    private static HowARunGoesSource Source(IListedProjects listed, IRepositoryFiles? files = null)
    {
        var registry = Substitute.For<IAgentHarnessRegistry>();
        registry.Names.Returns(["claude", "opencode"]);
        registry.Supports(Arg.Any<string>()).Returns(true);

        return new HowARunGoesSource(
            listed,
            new ListedBoards(listed, new BoardOptions()),
            new ProfileLookup(files ?? Files()),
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
