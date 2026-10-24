using System.Text.Json;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Settings;
using KnowledgeNetwork.Orchestration.Startup;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Settings;

/// <summary>
/// Which projects this computer serves, what each one's shared file says, and what the files it
/// does not own say that has no effect.
/// </summary>
public sealed class ListedProjectsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void All_NoList_GivesTheToolCloneFoundFromBelow(bool gitIsFile)
    {
        using var folder = new TempFolder();
        var clone = Checkout(folder, "clone", shared: null, gitIsFile);
        var start = Path.Combine(clone, "bin", "Debug");
        Directory.CreateDirectory(start);

        var projects = New(folder, startFolder: start);

        projects.All.ShouldHaveSingleItem().Path.ShouldBe(clone);
        projects.UsesToolClone.ShouldBeTrue();
    }

    [Fact]
    public void All_OneHomeRepositoryInTheUserFile_IsAListOfOne()
    {
        using var folder = new TempFolder();
        var checkout = Checkout(folder, "one", Board("a", 2));

        var projects = New(folder, home: new HomeRepositoryOptions { HomeRepository = checkout });

        projects.All.ShouldHaveSingleItem().Path.ShouldBe(checkout);
        projects.UsesToolClone.ShouldBeFalse();
    }

    [Fact]
    public void All_TwoCheckouts_ReadsEachBoardFromItsOwnSharedFile()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2, started: "A"));
        var b = Checkout(folder, "b", Board("b", 3, started: "B"));

        var projects = New(folder, computer: Computer(a, b));

        projects.All
            .Select(project => (
                project.Path,
                project.Key!.Owner,
                project.Key.Number,
                project.Entry!.StatusMapping.RunStarted))
            .ShouldBe([(a, "a", 2, "A"), (b, "b", 3, "B")]);
    }

    [Fact]
    public void Ignored_BoardsInPersonalUserAndComputerFiles_ReportsEach()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2));
        Personal(a, """{ "Runs": {}, "Boards": [] }""");

        var user = UserFile(folder, """{ "Board": {}, "Boards": [] }""");
        var computer = ComputerFile(folder, """{ "StatusMapping": {} }""");
        var projects = New(folder, computer: Computer(a));

        projects.Ignored.ShouldContain(value => value.Key == "Runs" && value.File == PersonalPath(a));
        projects.Ignored.ShouldContain(value => value.Key == "Boards" && value.File == PersonalPath(a));
        projects.Ignored.ShouldContain(value => value.Key == "Board" && value.File == user);
        projects.Ignored.ShouldContain(value => value.Key == "Boards" && value.File == user);
        projects.Ignored.ShouldContain(value => value.Key == "StatusMapping" && value.File == computer);
    }

    [Fact]
    public void Ignored_RunsInASharedFile_ReportsIt()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", """{ "Board": { "Owner": "a", "ProjectNumber": 2 }, "Runs": {} }""");
        var projects = New(folder, computer: Computer(a));

        projects.Ignored.ShouldContain(value =>
            value.Key == "Runs" && value.File == SharedPath(a));
    }

    [Fact]
    public void All_BoardInTheUserFile_DoesNotChangeTheShippedBoardThatIsUsed()
    {
        using var built = new ConfiguredListedBoards(
            """{ "Board": { "Owner": "mine", "ProjectNumber": 9 } }""",
            """{ "Board": { "Owner": "computer", "ProjectNumber": 7 } }""");

        var only = built.Boards.All.ShouldHaveSingleItem();

        (only.Board.Owner, only.Board.ProjectNumber).ShouldBe(("shipped", 5));
    }

    [Fact]
    public void All_HomeRepositoryInTheUserFile_BindsAsAListOfOne()
    {
        using var folder = new TempFolder();
        var checkout = Checkout(folder, "a", Board("a", 2));

        using var built = new ConfiguredListedBoards(
            $$"""{ "HomeRepository": {{JsonSerializer.Serialize(checkout)}} }""");

        built.Projects.All.ShouldHaveSingleItem().Path.ShouldBe(checkout);
    }

    [Fact]
    public void All_UserHomeRepository_IsOverriddenByTheComputerList()
    {
        using var folder = new TempFolder();
        var one = Checkout(folder, "one", Board("a", 2));
        var two = Checkout(folder, "two", Board("b", 3));

        using var built = new ConfiguredListedBoards(
            $$"""{ "HomeRepository": {{JsonSerializer.Serialize(one)}} }""",
            $$"""{ "Computer": { "HomeRepositories": [{{JsonSerializer.Serialize(two)}}] } }""");

        built.Projects.All.ShouldHaveSingleItem().Path.ShouldBe(two);
    }

    [Fact]
    public void All_CheckoutWithNoSharedFile_HasNoBoardOrKey()
    {
        using var folder = new TempFolder();
        var checkout = Checkout(folder, "a", shared: null);
        var projects = New(folder, computer: Computer(checkout));

        var only = projects.All.ShouldHaveSingleItem();

        only.Entry.ShouldBeNull();
        only.Key.ShouldBeNull();
        only.Problem!.ShouldContain(SharedPath(checkout));
    }

    [Fact]
    public void All_SharedFileThatCannotBeRead_SaysSo()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", "{ not json");
        var projects = New(folder, computer: Computer(a));

        projects.All[0].Problem!.ShouldContain("could not be read");
    }

    [Fact]
    public async Task RepositoryAsync_APathThatIsNotACheckout_AddsNoSecondProblem()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "not-a-checkout");
        Directory.CreateDirectory(path);

        var projects = New(folder, home: new HomeRepositoryOptions { HomeRepository = path });
        var repository = await projects.RepositoryAsync(projects.All[0]);

        repository.Repository.ShouldBeNull();
        repository.Problem.ShouldBeNull();
    }

    [Fact]
    public void All_TwoProjectsNamingTheSameBoard_LeavesTheSecondOutWithTheSentence()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2));
        var b = Checkout(folder, "b", Board(" A ", 2));

        var projects = New(folder, computer: Computer(a, b));
        var second = projects.All[1];

        second.Key.ShouldBeNull();
        second.Clash.ShouldBe(
            $"a #2 is named by two projects, {a} and {b}. A board can belong to one project, "
            + "because it has one column mapping. The second is left out until one of them changes.");
    }

    [Fact]
    public void All_ThreeProjectsNamingTheSameBoard_LeavesEachLaterOneOut()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2));
        var b = Checkout(folder, "b", Board("a", 2));
        var c = Checkout(folder, "c", Board("a", 2));

        var projects = New(folder, computer: Computer(a, b, c));

        projects.All[1].Clash!.ShouldContain($"and {b}.");
        projects.All[2].Clash!.ShouldContain($"and {c}.");
        projects.All.Select(project => project.Key is not null).ShouldBe([true, false, false]);
    }

    [Fact]
    public void ClashesIn_ACandidateList_GivesTheSameSentence()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2));
        var b = Checkout(folder, "b", Board(" A ", 2));

        var projects = New(folder);
        var clashes = projects.ClashesIn([a, b]);

        clashes.ShouldHaveSingleItem().ShouldBe(
            $"a #2 is named by two projects, {a} and {b}. A board can belong to one project, "
            + "because it has one column mapping. The second is left out until one of them changes.");
    }

    [Theory]
    [InlineData("A", 2)]
    [InlineData(" a ", 2)]
    public void Find_KeyInAnotherCase_GivesTheProject(string owner, int number)
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2));
        var projects = New(folder, computer: Computer(a));

        projects.Find(owner, number)!.Path.ShouldBe(a);
    }

    [Theory]
    [InlineData("https://github.com/owner/name.git", "owner/name")]
    [InlineData("git@github.com:owner/name.git", "owner/name")]
    public async Task RepositoryAsync_AGitHubOrigin_GivesOwnerAndName(string origin, string expected)
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2));
        var projects = New(
            folder,
            computer: Computer(a),
            git: new ScriptedGit(_ => new ProcessResult(0, origin, "")));

        var repository = await projects.RepositoryAsync(projects.All[0]);

        repository.Repository.ShouldBe(expected);
        repository.Problem.ShouldBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://gitlab.com/owner/name.git")]
    public async Task RepositoryAsync_NoGitHubOrigin_GivesNullAndTheSentence(string? origin)
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2));
        var projects = New(
            folder,
            computer: Computer(a),
            git: new ScriptedGit(_ => origin is null
                ? new ProcessResult(1, "", "fatal: no such remote")
                : new ProcessResult(0, origin, "")));

        var repository = await projects.RepositoryAsync(projects.All[0]);

        repository.Repository.ShouldBeNull();
        repository.Problem.ShouldBe(
            $"{a} has no GitHub remote named origin, so its profiles cannot be read.");
    }

    [Fact]
    public void All_APathThatIsNotACheckout_IsReportedAndGivesNoBoard()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "not-a-checkout");
        Directory.CreateDirectory(Path.Combine(path, ".kncode"));
        File.WriteAllText(SharedPath(path), Board("a", 2));

        var projects = New(folder, home: new HomeRepositoryOptions { HomeRepository = path });

        var only = projects.All.ShouldHaveSingleItem();

        only.Entry.ShouldBeNull();
        only.Problem.ShouldBe($"{path} is not a git checkout on this computer.");
    }

    [Fact]
    public void All_SharedFileEditedOnDisk_IsReadOnTheNextAsk()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2));
        var projects = New(folder, computer: Computer(a));

        projects.All[0].Key!.Owner.ShouldBe("a");

        File.WriteAllText(SharedPath(a), Board("b", 3));

        projects.All[0].Key!.Owner.ShouldBe("b");
    }

    private static ListedProjects New(
        TempFolder folder,
        ComputerOptions? computer = null,
        HomeRepositoryOptions? home = null,
        string? startFolder = null,
        IGitRunner? git = null)
    {
        var user = UserFolder.Resolve(Path.Combine(folder.Path, "user"));
        Directory.CreateDirectory(user.Path);

        return new ListedProjects(
            new FixedOptions<ComputerOptions>(computer ?? new ComputerOptions()),
            new FixedOptions<HomeRepositoryOptions>(home ?? new HomeRepositoryOptions()),
            user,
            git ?? new ScriptedGit(_ => new ProcessResult(1, "", "")),
            startFolder ?? Path.Combine(folder.Path, "no-clone"));
    }

    private static ComputerOptions Computer(params string[] paths) =>
        new() { HomeRepositories = [.. paths] };

    private static string Checkout(TempFolder folder, string name, string? shared, bool gitIsFile = false)
    {
        var path = Path.Combine(folder.Path, name);
        Directory.CreateDirectory(path);

        var git = Path.Combine(path, ".git");

        if (gitIsFile)
        {
            File.WriteAllText(git, "gitdir: elsewhere");
        }
        else
        {
            Directory.CreateDirectory(git);
        }

        if (shared is not null)
        {
            Directory.CreateDirectory(Path.Combine(path, ".kncode"));
            File.WriteAllText(SharedPath(path), shared);
        }

        return path;
    }

    private static void Personal(string checkout, string json)
    {
        Directory.CreateDirectory(Path.Combine(checkout, ".kncode"));
        File.WriteAllText(PersonalPath(checkout), json);
    }

    private static string UserFile(TempFolder folder, string json)
    {
        var user = UserFolder.Resolve(Path.Combine(folder.Path, "user"));
        Directory.CreateDirectory(user.Path);
        File.WriteAllText(user.SettingsFile, json);

        return user.SettingsFile;
    }

    private static string ComputerFile(TempFolder folder, string json)
    {
        var user = UserFolder.Resolve(Path.Combine(folder.Path, "user"));
        Directory.CreateDirectory(user.Path);
        File.WriteAllText(user.ComputerFile, json);

        return user.ComputerFile;
    }

    private static string Board(string owner, int number, string? started = null)
    {
        var mapping = started is null ? "{}" : $$"""{ "RunStarted": "{{started}}" }""";

        return $$"""
            {
              "Board": { "Owner": "{{owner}}", "ProjectNumber": {{number}} },
              "StatusMapping": {{mapping}}
            }
            """;
    }

    private static string SharedPath(string checkout) =>
        Path.Combine(checkout, ".kncode", "settings.json");

    private static string PersonalPath(string checkout) =>
        Path.Combine(checkout, ".kncode", "settings.local.json");

    private sealed class ScriptedGit(Func<string, ProcessResult> answer) : IGitRunner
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
            Task.FromResult(answer(workingDirectory));
    }
}
