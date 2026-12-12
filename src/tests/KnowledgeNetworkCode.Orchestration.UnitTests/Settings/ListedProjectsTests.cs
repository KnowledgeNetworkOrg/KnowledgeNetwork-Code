using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Settings;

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
        Personal(a, """{ "Runs": {}, "Harnesses": {}, "Boards": [] }""");

        var user = UserFile(folder, """{ "Board": {}, "Boards": [] }""");
        var computer = ComputerFile(folder, """{ "StatusMapping": {} }""");
        var projects = New(folder, computer: Computer(a));

        projects.Ignored.ShouldContain(value => value.Key == "Runs" && value.File == PersonalPath(a));
        projects.Ignored.ShouldContain(value => value.Key == "Harnesses" && value.File == PersonalPath(a));
        projects.Ignored.ShouldContain(value => value.Key == "Boards" && value.File == PersonalPath(a));
        projects.Ignored.ShouldContain(value => value.Key == "Board" && value.File == user);
        projects.Ignored.ShouldContain(value => value.Key == "Boards" && value.File == user);
        projects.Ignored.ShouldContain(value => value.Key == "StatusMapping" && value.File == computer);
    }

    [Fact]
    public void Ignored_RunsAndHarnessesInASharedFile_ReportsEach()
    {
        using var folder = new TempFolder();
        var a = Checkout(
            folder,
            "a",
            """{ "Board": { "Owner": "a", "ProjectNumber": 2 }, "Runs": {}, "Harnesses": {} }""");
        var projects = New(folder, computer: Computer(a));

        projects.Ignored.ShouldContain(value =>
            value.Key == "Runs" && value.File == SharedPath(a));
        projects.Ignored.ShouldContain(value =>
            value.Key == "Harnesses" && value.File == SharedPath(a));
    }

    [Fact]
    public void Ignored_ChatInAPersonalAndASharedFile_ReportsEachWithTheUsualReason()
    {
        using var folder = new TempFolder();
        var a = Checkout(
            folder,
            "a",
            """{ "Board": { "Owner": "a", "ProjectNumber": 2 }, "Chat": {} }""");
        Personal(a, """{ "Chat": {} }""");
        var projects = New(folder, computer: Computer(a));

        const string reason =
            "These settings are read from the user and computer files, not from a project's file.";

        projects.Ignored.ShouldContain(value =>
            value.Key == "Chat" && value.File == PersonalPath(a) && value.Why == reason);
        projects.Ignored.ShouldContain(value =>
            value.Key == "Chat" && value.File == SharedPath(a) && value.Why == reason);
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
        var clashes = projects.ClashesIn([a, b], []);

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

    [Fact]
    public async Task All_AGitHubCopy_ReadsTheCopysBoardNotTheCheckouts()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles();
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        files.File = new RepositoryFile(Board("remote", 3), "blob", Unreadable: false);
        await copies.ReadAsync(a, "owner/name", null);

        var projects = New(folder, computer: Computer(a), git: GitHub(), copies: copies);

        await projects.RepositoryAsync(projects.All[0]);

        var only = projects.All.ShouldHaveSingleItem();

        only.Key!.Owner.ShouldBe("remote");
        only.ReadFrom.ShouldBe(ProjectReadFrom.GitHub);
        only.SharedText!.ShouldContain("remote");
        only.SharedFile.ShouldBe("owner/name at main: .kncode/settings.json");
    }

    [Fact]
    public async Task All_PickWithNoBranch_HasTheSentenceAndTheEarlierBoard()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles();
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        files.File = new RepositoryFile(Board("remote", 3), "blob", Unreadable: false);
        await copies.ReadAsync(a, "owner/name", "release");

        files.Head = new RepositoryHead("main", null);
        await copies.ReadAsync(a, "owner/name", "release");

        var projects = New(
            folder,
            computer: new ComputerOptions
            {
                HomeRepositories = [a],
                PickedBranches = [new PickedBranch { Path = a, Branch = "release" }],
            },
            git: GitHub(),
            copies: copies);

        await projects.RepositoryAsync(projects.All[0]);

        var only = projects.All.ShouldHaveSingleItem();

        only.MissingBranch.ShouldBe("release");
        only.Problem.ShouldBe("release is not a branch of owner/name on GitHub. Pick another branch.");
        only.Entry.ShouldBeNull();
        only.Key.ShouldBeNull();
        only.EarlierBoard.ShouldBe(new ProjectKey("remote", 3));
        only.SharedText.ShouldBeNull();
    }

    [Fact]
    public async Task All_NoCopyYet_ReadsTheCheckoutAndSaysWhy()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles { Held = new TaskCompletionSource<RepositoryHead>() };
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);

        var projects = New(folder, computer: Computer(a), git: GitHub(), copies: copies);

        await projects.RepositoryAsync(projects.All[0]);

        var only = projects.All.ShouldHaveSingleItem();

        only.ReadFrom.ShouldBe(ProjectReadFrom.Checkout);
        only.Entry!.Board.Owner.ShouldBe("local");
        only.ReadProblem!.ShouldContain("could not be read on GitHub");
        only.ReadProblem!.ShouldContain("The first read has not finished.");

        files.Held.SetResult(new RepositoryHead("main", "abc"));
        await copies.ReadsUnderWay;
    }

    [Fact]
    public async Task RepositoryAsync_RunsInACopy_NamesIgnoredEntriesWithTheRepositoryAndBranch()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles();
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        files.File = new RepositoryFile(
            """{ "Board": { "Owner": "remote", "ProjectNumber": 3 }, "Runs": {}, "Harnesses": {} }""",
            "blob",
            Unreadable: false);
        await copies.ReadAsync(a, "owner/name", null);

        var projects = New(folder, computer: Computer(a), git: GitHub(), copies: copies);

        await projects.RepositoryAsync(projects.All[0]);

        projects.Ignored.ShouldContain(value =>
            value.Key == "Runs" && value.File == "owner/name at main: .kncode/settings.json");
        projects.Ignored.ShouldContain(value =>
            value.Key == "Harnesses" && value.File == "owner/name at main: .kncode/settings.json");
    }

    [Fact]
    public async Task All_OneProjectsBranchGone_LeavesAnotherProjectsBoardAlone()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local-a", 1));
        var b = Checkout(folder, "b", Board("local-b", 2));
        var files = new PretendRepositoryFiles();
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        await copies.ReadAsync(a, "owner/a", "gone");
        files.Head = new RepositoryHead("main", null);
        await copies.ReadAsync(a, "owner/a", "gone");

        files.Head = new RepositoryHead("main", "abc");
        files.File = new RepositoryFile(Board("local-b", 2), "blob", Unreadable: false);
        await copies.ReadAsync(b, "owner/b", null);

        var projects = New(
            folder,
            computer: new ComputerOptions
            {
                HomeRepositories = [a, b],
                PickedBranches = [new PickedBranch { Path = a, Branch = "gone" }],
            },
            git: new ScriptedGit(working => working == a
                ? new ProcessResult(0, "https://github.com/owner/a.git", "")
                : new ProcessResult(0, "https://github.com/owner/b.git", "")),
            copies: copies);

        foreach (var project in projects.All)
        {
            await projects.RepositoryAsync(project);
        }

        projects.All.Select(project => project.Path).ShouldBe([a, b]);
        projects.All[1].Key!.Owner.ShouldBe("local-b");
        projects.All[0].MissingBranch.ShouldBe("gone");
    }

    [Fact]
    public async Task ReadAsync_ANewPickSavedAgainAfterItsRefusal_StillGivesTheMissingBranch()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles { Head = new RepositoryHead("main", null) };
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        var projects = New(folder, computer: Computer(a), git: GitHub(), copies: copies);
        PickedBranch[] picks = [new() { Path = a, Branch = "gone" }];

        var first = await projects.ReadAsync([a], picks, onlyMissing: true);
        var second = await projects.ReadAsync([a], picks, onlyMissing: true);

        const string sentence = "gone is not a branch of owner/name on GitHub. Pick another branch.";
        first.ShouldHaveSingleItem().BranchMissing.ShouldBe(sentence);
        second.ShouldHaveSingleItem().BranchMissing.ShouldBe(sentence);
        second[0].Failure.ShouldBeNull();
    }

    [Fact]
    public async Task ReadAsync_ANewPickWhoseBranchWasMadeAfterItsRefusal_IsAskedAgainAndPasses()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles { Head = new RepositoryHead("main", null) };
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        var projects = New(folder, computer: Computer(a), git: GitHub(), copies: copies);
        PickedBranch[] picks = [new() { Path = a, Branch = "release" }];

        await projects.ReadAsync([a], picks, onlyMissing: true);
        files.Head = new RepositoryHead("main", "def");
        files.File = new RepositoryFile(Board("remote", 3), "blob", Unreadable: false);
        var again = await projects.ReadAsync([a], picks, onlyMissing: true);

        again.ShouldHaveSingleItem().BranchMissing.ShouldBeNull();
        again[0].Failure.ShouldBeNull();
    }

    [Fact]
    public async Task ReadAsync_ANewPickThatAlreadyHasACopy_IsNotAskedAgain()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles
        {
            File = new RepositoryFile(Board("remote", 3), "blob", Unreadable: false),
        };
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        await copies.ReadAsync(a, "owner/name", "dev");
        var projects = New(folder, computer: Computer(a), git: GitHub(), copies: copies);
        files.Heads = 0;

        var read = await projects.ReadAsync([a], [new PickedBranch { Path = a, Branch = "dev" }], onlyMissing: true);

        read.ShouldHaveSingleItem().BranchMissing.ShouldBeNull();
        files.Heads.ShouldBe(0);
    }

    [Fact]
    public async Task ReadAsync_AStoredPickWhoseBranchIsMissing_IsNotAskedAgain()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles { Head = new RepositoryHead("main", null) };
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        await copies.ReadAsync(a, "owner/name", "gone");
        var projects = New(folder, computer: Picked(a, "gone"), git: GitHub(), copies: copies);
        files.Heads = 0;

        var read = await projects.ReadAsync([a], [new PickedBranch { Path = a, Branch = "gone" }], onlyMissing: true);

        read.ShouldHaveSingleItem().BranchMissing.ShouldNotBeNull();
        files.Heads.ShouldBe(0);
    }

    [Fact]
    public async Task ReadAsync_AStoredPick_KeepsTheProjectsDefaultCopyForASaveThatDropsThePick()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles
        {
            File = new RepositoryFile(Board("remote", 3), "blob", Unreadable: false),
        };
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        await copies.ReadAsync(a, "owner/name", null);
        await copies.ReadAsync(a, "owner/name", "dev");

        var projects = New(folder, computer: Picked(a, "dev"), git: GitHub(), copies: copies);
        await projects.RepositoryAsync(projects.All[0]);

        await projects.ReadAsync([a], [new PickedBranch { Path = a, Branch = "dev" }], onlyMissing: true);

        copies.Find(a, null).ShouldNotBeNull();
        projects.WithList([a], []).ShouldHaveSingleItem().ReadFrom.ShouldBe(ProjectReadFrom.GitHub);
    }

    [Fact]
    public async Task ReadAsync_ACandidateWithoutTheStoredPick_KeepsTheStoredPicksCopyAndEarlierBoard()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles();
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        files.File = new RepositoryFile(Board("remote", 3), "blob", Unreadable: false);
        await copies.ReadAsync(a, "owner/name", "gone");
        files.Head = new RepositoryHead("main", null);
        await copies.ReadAsync(a, "owner/name", "gone");

        var projects = New(folder, computer: Picked(a, "gone"), git: GitHub(), copies: copies);
        await projects.RepositoryAsync(projects.All[0]);

        await projects.ReadAsync([a], [new PickedBranch { Path = a, Branch = "other" }], onlyMissing: true);

        copies.Find(a, "gone")!.EarlierText!.ShouldContain("remote");
        var only = projects.All.ShouldHaveSingleItem();
        only.MissingBranch.ShouldBe("gone");
        only.EarlierBoard.ShouldBe(new ProjectKey("remote", 3));
    }

    [Fact]
    public async Task All_StoredPickIsTheDefaultBranch_ReadsItsCopyAndStartsNoRead()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles
        {
            File = new RepositoryFile(Board("remote", 3), "blob", Unreadable: false),
        };
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        await copies.ReadAsync(a, "owner/name", "main");

        var projects = New(folder, computer: Picked(a, "main"), git: GitHub(), copies: copies);
        await projects.RepositoryAsync(projects.All[0]);
        files.Heads = 0;

        var only = projects.All.ShouldHaveSingleItem();
        await copies.ReadsUnderWay;

        only.ReadFrom.ShouldBe(ProjectReadFrom.GitHub);
        only.Key.ShouldBe(new ProjectKey("remote", 3));
        files.Heads.ShouldBe(0);
    }

    [Theory]
    [InlineData(
        null,
        "There is no .kncode/settings.json on main of owner/name. Commit the board and its column mapping there.")]
    [InlineData(
        "binary",
        "The .kncode/settings.json on main of owner/name could not be read. Fix it there, or commit the board and its column mapping in that file.")]
    [InlineData(
        "{ not json",
        "The .kncode/settings.json on main of owner/name could not be read. Fix it there, or commit the board and its column mapping in that file.")]
    public async Task All_ACopyWithNoBoardToRead_GivesItsSentenceAndDoesNotReadTheCheckout(
        string? text,
        string sentence)
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles
        {
            File = text switch
            {
                null => null,
                "binary" => new RepositoryFile(null, "blob", Unreadable: true),
                _ => new RepositoryFile(text, "blob", Unreadable: false),
            },
        };
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        await copies.ReadAsync(a, "owner/name", null);

        var projects = New(folder, computer: Computer(a), git: GitHub(), copies: copies);
        await projects.RepositoryAsync(projects.All[0]);

        var only = projects.All.ShouldHaveSingleItem();

        only.Problem.ShouldBe(sentence);
        only.Entry.ShouldBeNull();
        only.Key.ShouldBeNull();
        only.ReadFrom.ShouldBe(ProjectReadFrom.GitHub);
    }

    [Fact]
    public async Task All_NoCopyAndGitHubDoesNotKnowTheRepository_ReadsTheCheckoutAndSaysWhy()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles
        {
            Failure = new GitHubCliException("Could not resolve to a Repository.", notFound: true),
        };
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        await copies.ReadAsync(a, "owner/name", null);

        var projects = New(folder, computer: Computer(a), git: GitHub(), copies: copies);
        await projects.RepositoryAsync(projects.All[0]);

        var only = projects.All.ShouldHaveSingleItem();
        await copies.ReadsUnderWay;

        only.ReadFrom.ShouldBe(ProjectReadFrom.Checkout);
        only.Key.ShouldBe(new ProjectKey("local", 9));
        only.ReadProblem.ShouldBe(
            $"owner/name could not be read on GitHub, so its board is read from the checkout at {a} "
            + "until it can. GitHub has no repository owner/name that this account can see.");
    }

    [Fact]
    public async Task All_NoGitHubOrigin_ReadsTheCheckoutAndSaysNothingNew()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var projects = New(
            folder,
            computer: Computer(a),
            git: new ScriptedGit(_ => new ProcessResult(1, "", "fatal: no such remote")));

        await projects.RepositoryAsync(projects.All[0]);

        var only = projects.All.ShouldHaveSingleItem();

        only.ReadFrom.ShouldBe(ProjectReadFrom.Checkout);
        only.SharedFile.ShouldBe(SharedPath(a));
        only.Key.ShouldBe(new ProjectKey("local", 9));
        only.ReadProblem.ShouldBeNull();
    }

    [Fact]
    public async Task ClashesIn_TwoCopiesNamingOneBoard_GivesTheSentenceThoughTheCheckoutsDiffer()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local-a", 1));
        var b = Checkout(folder, "b", Board("local-b", 2));
        var files = new PretendRepositoryFiles
        {
            File = new RepositoryFile(Board("remote", 3), "blob", Unreadable: false),
        };
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        await copies.ReadAsync(a, "owner/name", null);
        await copies.ReadAsync(b, "owner/name", null);

        var projects = New(folder, computer: Computer(a, b), git: GitHub(), copies: copies);
        await projects.RepositoryAsync(projects.All[0]);
        await projects.RepositoryAsync(projects.All[1]);

        projects.ClashesIn([a, b], []).ShouldHaveSingleItem().ShouldStartWith(
            $"remote #3 is named by two projects, {a} and {b}.");
        projects.All[1].Clash.ShouldNotBeNull();
    }

    [Fact]
    public async Task WithList_ANewPick_ReadsTheCopyForThatPick()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles
        {
            File = new RepositoryFile(Board("remote", 3), "blob", Unreadable: false),
        };
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        await copies.ReadAsync(a, "owner/name", null);
        files.Head = new RepositoryHead("main", "def");
        files.File = new RepositoryFile(Board("remote-dev", 4), "blob2", Unreadable: false);
        await copies.ReadAsync(a, "owner/name", "dev");

        var projects = New(folder, computer: Computer(a), git: GitHub(), copies: copies);
        await projects.RepositoryAsync(projects.All[0]);

        var picked = projects.WithList([a], [new PickedBranch { Path = a, Branch = "dev" }]).ShouldHaveSingleItem();

        picked.Key.ShouldBe(new ProjectKey("remote-dev", 4));
        picked.Branch.ShouldBe("dev");
        picked.SharedFile.ShouldBe("owner/name at dev: .kncode/settings.json");
        projects.All[0].Key.ShouldBe(new ProjectKey("remote", 3));
    }

    [Fact]
    public async Task All_APickForACheckoutThatIsNotListed_HasNoEffect()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var other = Checkout(folder, "other", Board("other", 8));
        var files = new PretendRepositoryFiles
        {
            File = new RepositoryFile(Board("remote", 3), "blob", Unreadable: false),
        };
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        await copies.ReadAsync(a, "owner/name", null);

        var projects = New(
            folder,
            computer: new ComputerOptions
            {
                HomeRepositories = [a],
                PickedBranches = [new PickedBranch { Path = other, Branch = "dev" }],
            },
            git: GitHub(),
            copies: copies);
        await projects.RepositoryAsync(projects.All[0]);

        var only = projects.All.ShouldHaveSingleItem();

        only.Key.ShouldBe(new ProjectKey("remote", 3));
        only.Branch.ShouldBe("main");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{ not json")]
    public async Task All_BranchGoneWithNoEarlierBoardToRead_HasNoEarlierBoard(string? earlierText)
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("local", 9));
        var files = new PretendRepositoryFiles();
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);

        if (earlierText is not null)
        {
            files.File = new RepositoryFile(earlierText, "blob", Unreadable: false);
            await copies.ReadAsync(a, "owner/name", "gone");
        }

        files.Head = new RepositoryHead("main", null);
        await copies.ReadAsync(a, "owner/name", "gone");

        var projects = New(folder, computer: Picked(a, "gone"), git: GitHub(), copies: copies);
        await projects.RepositoryAsync(projects.All[0]);

        var only = projects.All.ShouldHaveSingleItem();

        only.MissingBranch.ShouldBe("gone");
        only.EarlierBoard.ShouldBeNull();
        only.Entry.ShouldBeNull();
    }

    [Fact]
    public void All_ProfileKeys_AreReadFromTheirOwnFiles()
    {
        using var folder = new TempFolder();
        var a = Checkout(
            folder,
            "a",
            """
            {
              "Board": { "Owner": "a", "ProjectNumber": 2 },
              "DefaultProfile": "team"
            }
            """);
        Personal(a, """{ "ActiveProfile": "mine" }""");

        var projects = New(folder, computer: Computer(a));
        var project = projects.All.ShouldHaveSingleItem();

        project.DefaultProfile.ShouldBe("team");
        project.ActiveProfile.ShouldBe("mine");
        project.OverridesProblem.ShouldBeNull();
    }

    [Fact]
    public void All_APersonalFileWithOverrides_ReportsThemIgnored()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2));
        Personal(a, """{ "ActiveProfile": "mine", "Overrides": { "Level": "Strict" } }""");

        var projects = New(folder, computer: Computer(a));
        var project = projects.All.ShouldHaveSingleItem();

        project.ActiveProfile.ShouldBe("mine");
        project.OverridesProblem.ShouldBeNull();
        projects.Ignored.ShouldContain(value =>
            value.Key == "Overrides"
            && value.File == PersonalPath(a)
            && value.Why == "Overrides are no longer read; your own values live in your run profiles.");
    }

    [Fact]
    public void Ignored_TheUserFilesRunProfiles_AreNotReportedIgnored()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2));
        UserFile(folder, """{ "RunProfiles": { "Mine": { "Level": "Strict" } }, "DefaultRunProfile": "Mine" }""");

        var projects = New(folder, computer: Computer(a));

        projects.Ignored.ShouldNotContain(value => value.Key == "RunProfiles" || value.Key == "DefaultRunProfile");
    }

    [Fact]
    public async Task SetActiveProfileAsync_APersonalFileWithOtherKeys_KeepsThemAll()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2));
        Personal(
            a,
            """{ "Overrides": { "Level": "Strict", "Unknown": 1 }, "SomethingElse": true }""");
        var projects = New(folder, computer: Computer(a));

        await projects.SetActiveProfileAsync("a", 2, "team");

        using var document = JsonDocument.Parse(File.ReadAllText(PersonalPath(a)));
        var root = document.RootElement;

        root.GetProperty("ActiveProfile").GetString().ShouldBe("team");
        root.GetProperty("Overrides").GetProperty("Level").GetString().ShouldBe("Strict");
        root.GetProperty("Overrides").GetProperty("Unknown").GetInt32().ShouldBe(1);
        root.GetProperty("SomethingElse").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task SetActiveProfileAsync_RemovingIt_LeavesEveryOtherKey()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2));
        Personal(a, """{ "ActiveProfile": "team", "Overrides": { "Level": "Strict" } }""");
        var projects = New(folder, computer: Computer(a));

        await projects.SetActiveProfileAsync("a", 2, null);

        using var document = JsonDocument.Parse(File.ReadAllText(PersonalPath(a)));
        var root = document.RootElement;

        root.TryGetProperty("ActiveProfile", out _).ShouldBeFalse();
        root.GetProperty("Overrides").GetProperty("Level").GetString().ShouldBe("Strict");
    }

    [Fact]
    public async Task SetActiveProfileAsync_APersonalFileThatCannotBeRead_IsRefusedAndLeftAsItWas()
    {
        using var folder = new TempFolder();
        var a = Checkout(folder, "a", Board("a", 2));
        Personal(a, "{ not json");
        var before = File.ReadAllBytes(PersonalPath(a));
        var projects = New(folder, computer: Computer(a));

        var refused = await Should.ThrowAsync<ArgumentException>(
            () => projects.SetActiveProfileAsync("a", 2, "team"));

        refused.Message.ShouldBe(
            $"{PersonalPath(a)} could not be read, so your own settings for this project cannot be applied. "
            + "Fix or remove it.");
        File.ReadAllBytes(PersonalPath(a)).ShouldBe(before);
    }

    public static TheoryData<string, string> IgnoredProfileKeys => new()
    {
        { "shared", "ActiveProfile" },
        { "shared", "Overrides" },
        { "personal", "DefaultProfile" },
        { "user", "DefaultProfile" },
        { "user", "ActiveProfile" },
        { "user", "Overrides" },
    };

    [Theory]
    [MemberData(nameof(IgnoredProfileKeys))]
    public void All_ProfileKeyInAFileItDoesNotBelongTo_IsReportedAsIgnored(string file, string key)
    {
        using var folder = new TempFolder();
        var value = key == "Overrides" ? "{}" : "\"team\"";
        var body = $$"""{ "{{key}}": {{value}} }""";
        var a = Checkout(folder, "a", file == "shared" ? body : Board("local", 9));
        string expected;

        switch (file)
        {
            case "shared":
                expected = SharedPath(a);

                break;

            case "personal":
                Personal(a, body);
                expected = PersonalPath(a);

                break;

            default:
                expected = UserFile(folder, body);

                break;
        }

        var projects = New(folder, computer: Computer(a));

        projects.Ignored.ShouldContain(value => value.Key == key && value.File == expected);
    }

    private static IGitRunner GitHub() =>
        new ScriptedGit(_ => new ProcessResult(0, "https://github.com/owner/name.git", ""));

    private static ListedProjects New(
        TempFolder folder,
        ComputerOptions? computer = null,
        HomeRepositoryOptions? home = null,
        string? startFolder = null,
        IGitRunner? git = null,
        SharedFileCopies? copies = null)
    {
        var user = UserFolder.Resolve(Path.Combine(folder.Path, "user"));
        Directory.CreateDirectory(user.Path);

        return new ListedProjects(
            new FixedOptions<ComputerOptions>(computer ?? new ComputerOptions()),
            new FixedOptions<HomeRepositoryOptions>(home ?? new HomeRepositoryOptions()),
            user,
            git ?? new ScriptedGit(_ => new ProcessResult(1, "", "")),
            copies ?? SharedFileCopiesBuilder.Refusing(folder),
            startFolder ?? Path.Combine(folder.Path, "no-clone"));
    }

    private static ComputerOptions Computer(params string[] paths) =>
        new() { HomeRepositories = [.. paths] };

    private static ComputerOptions Picked(string path, string branch) =>
        new()
        {
            HomeRepositories = [path],
            PickedBranches = [new PickedBranch { Path = path, Branch = branch }],
        };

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
