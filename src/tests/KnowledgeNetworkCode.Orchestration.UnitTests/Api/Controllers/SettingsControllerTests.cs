using KnowledgeNetworkCode.Api.Controllers;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Api.Controllers;

/// <summary>
/// What the settings page is told about each project: its board's title and columns, or why it has
/// none, and which saves are refused.
/// </summary>
public sealed class SettingsControllerTests : IDisposable
{
    private readonly List<TempFolder> _folders = [];

    [Fact]
    public async Task Get_TwoProjectsOneWithoutABoard_GivesEachItsOwnReadInProjectOrder()
    {
        var first = ListedBoardsBuilder.Project(
            ListedBoardsBuilder.Entry("acme", 1, new StatusMappingOptions { PullRequestOpened = "Removed" }));
        var second = new ListedProject
        {
            Path = "C:/two",
            SharedFile = "C:/two/.kncode/settings.json",
            PersonalFile = "C:/two/.kncode/settings.local.json",
            Problem = "There is no C:/two/.kncode/settings.json.",
        };

        var built = NewController(first, second);
        built.Client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>())
            .Returns(Board("Knowledge Network - Code", "Ready", "In progress"));

        var view = await Get(built.Controller);

        view.Projects.Count.ShouldBe(2);
        view.Projects[0].Title.ShouldBe("Knowledge Network - Code");
        view.Projects[0].Key.ShouldBe("acme #1");
        view.Projects[0].Owner.ShouldBe("acme");
        view.Projects[0].Number.ShouldBe(1);
        view.Projects[0].AvailableStatuses.ShouldBe(["Ready", "In progress"]);
        view.Projects[0].BoardError.ShouldBeNull();
        view.Projects[0].MissingStatuses.Select(missing => missing.Status).ShouldBe(["Removed"]);
        view.Projects[1].Key.ShouldBeNull();
        view.Projects[1].Owner.ShouldBeNull();
        view.Projects[1].Title.ShouldBeNull();
        view.Projects[1].BoardError.ShouldBe("There is no C:/two/.kncode/settings.json.");
        view.Projects[1].AvailableStatuses.ShouldBeEmpty();
        view.Projects[1].Profile.ShouldBeNull();
    }

    [Fact]
    public async Task Get_AProjectWithNoGitHubRepository_ListsNoProfilesAndShowsTheShippedRows()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository(
                null,
                "C:/one has no GitHub remote named origin, so its profiles cannot be read."));
        built.How.ForProjectAsync(Arg.Any<ListedProject>(), Arg.Any<ProjectRepository>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Found(
                "default",
                notice: "C:/one has no GitHub remote named origin, so its profiles cannot be read.")));

        var profile = (await Get(built.Controller)).Projects.ShouldHaveSingleItem().Profile!;

        profile.Profiles.ShouldBeEmpty();
        profile.CanSwitch.ShouldBeFalse();
        profile.Notice.ShouldBe(
            "C:/one has no GitHub remote named origin, so its profiles cannot be read.");
        profile.Values.Count.ShouldBe(8);
    }

    [Fact]
    public async Task Get_BoardCannotBeRead_GivesANullTitle()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("beta", 2));
        var built = NewController(project);
        built.Client.GetBoardAsync("beta", 2, Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("beta cannot be reached"));

        var view = await Get(built.Controller);

        view.Projects[0].Title.ShouldBeNull();
        view.Projects[0].BoardError.ShouldBe("beta cannot be reached");
    }

    [Fact]
    public async Task Get_EveryReviewLevel_ServesWhatTheSecondReviewerDoes()
    {
        var built = NewController();

        var view = await Get(built.Controller);

        view.Levels.Select(level => level.SecondReviewer).ShouldBe(
        [
            "joins after 2 reviews, and signs off",
            "joins after 3 reviews, and signs off",
            "signs off",
            "signs off",
            null,
        ]);
    }

    [Theory]
    [InlineData("mine", null, "mine", "your choice")]
    [InlineData(null, "team", "team", "the team's default")]
    [InlineData(null, null, "default", "the tool's default")]
    public async Task Get_ActiveProfile_ShowsTheNameAndWhyItIsActive(
        string? active,
        string? shared,
        string found,
        string why)
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            ActiveProfile = active,
            DefaultProfile = shared,
            Branch = "main",
        };
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));
        built.How.ForProjectAsync(Arg.Any<ListedProject>(), Arg.Any<ProjectRepository>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Found(found)));

        var profile = (await Get(built.Controller)).Projects.ShouldHaveSingleItem().Profile!;

        profile.ActiveProfile.ShouldBe(found);
        profile.ActiveProfileFrom.ShouldBe(why);
        profile.Profiles.ShouldBe(["default"]);
        profile.Values.Count.ShouldBe(8);
    }

    [Fact]
    public async Task Get_ChosenNameNotFound_ShowsTheFallbackSentence()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            ActiveProfile = "mine",
            Branch = "main",
        };
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));
        built.How.ForProjectAsync(Arg.Any<ListedProject>(), Arg.Any<ProjectRepository>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Found(
                "default",
                fallback: "'mine' was not found in acme/one at main on GitHub, so 'default' is used.")));

        var profile = (await Get(built.Controller)).Projects.ShouldHaveSingleItem().Profile!;

        profile.Fallback.ShouldBe(
            "'mine' was not found in acme/one at main on GitHub, so 'default' is used.");
    }

    [Fact]
    public async Task Get_OwnProfileSetsAValue_ShowsItAsOwnProfile()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            Branch = "main",
        };
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));
        built.How.ForProjectAsync(Arg.Any<ListedProject>(), Arg.Any<ProjectRepository>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Found("mine", new HowARunGoes { Level = "Strict" }, own: true)));

        var profile = (await Get(built.Controller)).Projects.ShouldHaveSingleItem().Profile!;

        profile.ProfileIsOwn.ShouldBeTrue();
        profile.ProfileRepository.ShouldBeNull();
        var row = profile.Values.Single(row => row.Key == "Level");
        row.Value.ShouldBe("Strict");
        row.Source.ShouldBe(ValueSource.OwnProfile);
        row.ProfileValue.ShouldBeNull();
    }

    [Fact]
    public async Task Get_OwnProfileLeavesAValueUnset_NamesTheToolsDefault()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            Branch = "main",
        };
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));
        built.How.ForProjectAsync(Arg.Any<ListedProject>(), Arg.Any<ProjectRepository>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Found("mine", new HowARunGoes(), own: true)));

        var row = (await Get(built.Controller)).Projects.ShouldHaveSingleItem().Profile!.Values
            .Single(row => row.Key == "Level");

        row.Value.ShouldBe("Balanced");
        row.Source.ShouldBe(ValueSource.ShippedProfile);
    }

    [Fact]
    public async Task Get_OwnDefaultInUse_SaysYourDefault()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            DefaultProfile = "team",
            Branch = "main",
        };
        var built = NewController(
            new OwnRunProfiles(
                "C:/user/settings.json",
                [new OwnRunProfile("mine", new HowARunGoes(), [])],
                "mine",
                null),
            project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));
        built.How.ForProjectAsync(Arg.Any<ListedProject>(), Arg.Any<ProjectRepository>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Found("mine", own: true)));

        var profile = (await Get(built.Controller)).Projects.ShouldHaveSingleItem().Profile!;

        profile.ActiveProfile.ShouldBe("mine");
        profile.ActiveProfileFrom.ShouldBe("your default");
    }

    [Fact]
    public async Task Get_OneProjectsGitHubReadFails_LeavesTheOtherProjectsRows()
    {
        var first = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            Branch = "main",
        };
        var second = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("beta", 2), "C:/two") with
        {
            Branch = "main",
        };
        var built = NewController(first, second);
        built.Listed.RepositoryAsync(Arg.Is<ListedProject>(project => project.Path == "C:/one"), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));
        built.Listed.RepositoryAsync(Arg.Is<ListedProject>(project => project.Path == "C:/two"), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("beta/two", null));
        built.Files.HeadAsync("acme/one", "main", Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("acme/one is away."));

        var view = await Get(built.Controller);

        view.Projects[0].Profile!.Problem.ShouldBe(
            "Could not read acme/one on GitHub to find its profile. acme/one is away.");
        view.Projects[0].Profile!.Values.ShouldBeEmpty();
        view.Projects[1].Profile!.Problem.ShouldBeNull();
        view.Projects[1].Profile!.Values.Count.ShouldBe(8);
    }

    [Fact]
    public async Task Get_AProfileThatCannotBeRead_KeepsTheNameAndTheSwitchInPlaceOfItsRows()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            Branch = "main",
            ActiveProfile = "mine",
        };
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));
        built.Files.FolderAsync("acme/one", "abc1234", ".kncode/profiles", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RepositoryFolderEntry>?>(
                [new RepositoryFolderEntry("mine", true, null)]));
        built.How.ForProjectAsync(
                Arg.Any<ListedProject>(),
                Arg.Any<ProjectRepository>(),
                Arg.Any<string>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new ArgumentException(
                ".kncode/profiles/mine in acme/one at abc1234 could not be read as a profile."));

        var profile = (await Get(built.Controller)).Projects.ShouldHaveSingleItem().Profile!;

        profile.ActiveProfile.ShouldBe("mine");
        profile.ActiveProfileFrom.ShouldBe("your choice");
        profile.CanSwitch.ShouldBeTrue();
        profile.Profiles.ShouldBe(["mine", "default"]);
        profile.Values.ShouldBeEmpty();
        profile.Problem.ShouldBe(
            ".kncode/profiles/mine in acme/one at abc1234 could not be read as a profile.");
    }

    [Fact]
    public async Task GetProject_AKeyedProject_AnswersItsProfileWithoutReadingTheBoard()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            Branch = "main",
        };
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));

        var result = await built.Controller.GetProject("acme", 1, CancellationToken.None);

        var profile = result.Result.ShouldBeOfType<OkObjectResult>().Value
            .ShouldBeOfType<ProjectProfileView>();

        profile.Key.ShouldBe("acme #1");
        profile.Values.Count.ShouldBe(8);
        await built.Client.DidNotReceive().GetBoardAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetProject_AKeyNoProjectHas_AnswersNotFound()
    {
        var built = NewController();

        var result = await built.Controller.GetProject("acme", 1, CancellationToken.None);

        result.Result.ShouldBeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task GetProject_AProjectSavedAMomentAgo_ReadsItFromTheComputerFile()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            Branch = "main",
        };
        var built = NewController();
        built.Store.ReadComputerFile().Returns(new ComputerOptions { HomeRepositories = ["C:/one"] });
        built.Listed.WithList(
                Arg.Is<IReadOnlyList<string>>(paths => paths.Contains("C:/one")),
                Arg.Any<IReadOnlyList<PickedBranch>>())
            .Returns([project]);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));

        var result = await built.Controller.GetProject("acme", 1, CancellationToken.None);

        var profile = result.Result.ShouldBeOfType<OkObjectResult>().Value
            .ShouldBeOfType<ProjectProfileView>();

        profile.Key.ShouldBe("acme #1");
    }

    [Fact]
    public async Task SetActiveProfile_AKnownName_IsWritten()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            Branch = "main",
        };
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));
        built.Files.FolderAsync("acme/one", "abc1234", ".kncode/profiles", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RepositoryFolderEntry>?>(
                [new RepositoryFolderEntry("team", true, null)]));
        built.How.ForProjectAsync(Arg.Any<ListedProject>(), Arg.Any<ProjectRepository>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Found("team")));
        built.Listed.SetActiveProfileAsync(Arg.Any<ListedProject>(), "team", Arg.Any<CancellationToken>())
            .Returns(project with { ActiveProfile = "team" });

        var result = await built.Controller.SetActiveProfile(
            "acme", 1, new ActiveProfileRequest("team"), CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>();
        await built.Listed.Received(1).SetActiveProfileAsync(
            Arg.Is<ListedProject>(one => one.Path == project.Path),
            "team",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetActiveProfile_AnOwnProfilesName_IsWritten()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            Branch = "main",
        };
        var built = NewController(
            new OwnRunProfiles(
                "C:/user/settings.json",
                [new OwnRunProfile("mine", new HowARunGoes(), [])],
                null,
                null),
            project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));
        built.Listed.SetActiveProfileAsync(Arg.Any<ListedProject>(), "mine", Arg.Any<CancellationToken>())
            .Returns(project with { ActiveProfile = "mine" });

        var result = await built.Controller.SetActiveProfile(
            "acme", 1, new ActiveProfileRequest("mine"), CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>();
        await built.Listed.Received(1).SetActiveProfileAsync(
            Arg.Is<ListedProject>(one => one.Path == project.Path),
            "mine",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetActiveProfile_ANameNotAmongTheProfiles_IsRefusedWithTheSentence()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            Branch = "main",
        };
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));

        var result = await built.Controller.SetActiveProfile(
            "acme", 1, new ActiveProfileRequest("gone"), CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<BadRequestObjectResult>();

        refused.Value!.GetType().GetProperty("error")!.GetValue(refused.Value).ShouldBe(
            "There is no profile 'gone' in acme/one on GitHub.");
        await built.Listed.DidNotReceive().SetActiveProfileAsync(
            Arg.Any<ListedProject>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetActiveProfile_AKeyNoProjectHas_AnswersNotFound()
    {
        var built = NewController();

        var result = await built.Controller.SetActiveProfile(
            "acme", 1, new ActiveProfileRequest("team"), CancellationToken.None);

        result.Result.ShouldBeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task ClearActiveProfile_Always_RemovesTheChoice()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            Branch = "main",
            ActiveProfile = "mine",
        };
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));
        built.Listed.SetActiveProfileAsync(Arg.Any<ListedProject>(), null, Arg.Any<CancellationToken>())
            .Returns(project with { ActiveProfile = null });

        var result = await built.Controller.ClearActiveProfile("acme", 1, CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>();
        await built.Listed.Received(1).SetActiveProfileAsync(
            Arg.Is<ListedProject>(one => one.Path == project.Path),
            null,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ClearActiveProfile_AKeyNoProjectHas_AnswersNotFound()
    {
        var built = NewController();

        var result = await built.Controller.ClearActiveProfile("acme", 1, CancellationToken.None);

        result.Result.ShouldBeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task SetActiveProfile_TheFileCannotBeWritten_AnswersFiveHundred()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            Branch = "main",
        };
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));
        built.Files.FolderAsync("acme/one", "abc1234", ".kncode/profiles", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RepositoryFolderEntry>?>(
                [new RepositoryFolderEntry("team", true, null)]));
        var failure = new SettingsWriteException(project.PersonalFile, new IOException());
        built.Listed.SetActiveProfileAsync(Arg.Any<ListedProject>(), "team", Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);

        var result = await built.Controller.SetActiveProfile(
            "acme", 1, new ActiveProfileRequest("team"), CancellationToken.None);

        var answer = result.Result.ShouldBeOfType<ObjectResult>();

        answer.StatusCode.ShouldBe(500);
        answer.Value!.GetType().GetProperty("error")!.GetValue(answer.Value).ShouldBe(
            $"Could not write {project.PersonalFile}. {failure.Message}");
    }

    [Fact]
    public async Task ClearActiveProfile_TheFileCannotBeWritten_AnswersFiveHundred()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            Branch = "main",
            ActiveProfile = "mine",
        };
        var built = NewController(project);
        var failure = new SettingsWriteException(project.PersonalFile, new IOException());
        built.Listed.SetActiveProfileAsync(Arg.Any<ListedProject>(), null, Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);

        var result = await built.Controller.ClearActiveProfile("acme", 1, CancellationToken.None);

        var answer = result.Result.ShouldBeOfType<ObjectResult>();

        answer.StatusCode.ShouldBe(500);
        answer.Value!.GetType().GetProperty("error")!.GetValue(answer.Value).ShouldBe(
            $"Could not write {project.PersonalFile}. {failure.Message}");
    }

    [Fact]
    public async Task SetActiveProfile_AProjectWithNoGitHubRepository_RefusesWithTheNoRemoteSentence()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository(
                null,
                "C:/one has no GitHub remote named origin, so its profiles cannot be read."));

        var result = await built.Controller.SetActiveProfile(
            "acme", 1, new ActiveProfileRequest("team"), CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<BadRequestObjectResult>();

        refused.Value!.GetType().GetProperty("error")!.GetValue(refused.Value).ShouldBe(
            "C:/one has no GitHub remote named origin, so its profiles cannot be read.");
    }

    [Fact]
    public async Task Put_BoardCarried_AnswersBadRequestAndSavesNothing()
    {
        var built = NewController();
        var settings = Complete();
        settings.Boards = [ListedBoardsBuilder.Entry("acme", 1)];

        var result = await built.Controller.Put(settings, CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<BadRequestObjectResult>();

        refused.Value!.GetType().GetProperty("error")!.GetValue(refused.Value).ShouldBe(
            "The board and its column mapping are read from each project's .kncode/settings.json, "
            + "and are changed there by pull request.");
        await built.Store.DidNotReceive().SaveAsync(Arg.Any<ToolSettings>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Put_SameBoardFromTwoProjects_AnswersBadRequestAndSavesNothing()
    {
        var built = NewController();
        var sentence =
            "acme #1 is named by two projects, C:/one and C:/two. A board can belong to one project, "
            + "because it has one column mapping. The second is left out until one of them changes.";

        built.Listed.ClashesIn(Arg.Any<IEnumerable<string>>(), Arg.Any<IReadOnlyList<PickedBranch>>()).Returns([sentence]);

        var result = await built.Controller.Put(Complete(), CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<BadRequestObjectResult>();

        refused.Value!.GetType().GetProperty("error")!.GetValue(refused.Value).ShouldBe(sentence);
        await built.Store.DidNotReceive().SaveAsync(Arg.Any<ToolSettings>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Put_CheckoutInsideTheDataFolder_AnswersBadRequestAndSavesNothing()
    {
        var built = NewController();
        var settings = Complete();
        settings.Computer.HomeRepositories = [Path.Combine(built.Data.Path, "inside")];

        var result = await built.Controller.Put(settings, CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<BadRequestObjectResult>();

        refused.Value!.GetType().GetProperty("error")!.GetValue(refused.Value).ShouldBe(
            "A project's checkout cannot be inside the data folder, because run working copies live there.");
        await built.Store.DidNotReceive().SaveAsync(Arg.Any<ToolSettings>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Get_ProjectLeftOutForASameBoardClash_HasNoKey()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1)) with
        {
            Key = null,
            Clash = "acme #1 is named by two projects.",
        };

        var built = NewController(project);
        built.Client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>())
            .Returns(Board("Knowledge Network - Code", "Ready"));

        var view = await Get(built.Controller);

        view.Projects[0].Key.ShouldBeNull();
        view.Projects[0].Clash.ShouldBe("acme #1 is named by two projects.");
    }

    [Fact]
    public async Task Put_AddingACheckout_ShowsTheNewProjectWhileTheListIsStillReloading()
    {
        var old = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1));
        var added = new ListedProject
        {
            Path = "C:/two",
            SharedFile = "C:/two/.kncode/settings.json",
            PersonalFile = "C:/two/.kncode/settings.local.json",
            Problem = "There is no C:/two/.kncode/settings.json.",
        };

        var built = NewController(old);
        var settings = Complete();
        settings.Computer.HomeRepositories = ["C:/one", "C:/two"];

        built.Store.SaveAsync(Arg.Any<ToolSettings>(), Arg.Any<CancellationToken>()).Returns(settings);
        built.Listed.WithList(Arg.Any<IReadOnlyList<string>>(), Arg.Any<IReadOnlyList<PickedBranch>>()).Returns([old, added]);
        built.Client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>())
            .Returns(Board("Knowledge Network - Code", "Ready"));

        var result = await built.Controller.Put(settings, CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<SettingsView>();

        view.Projects.Select(project => project.Path).ShouldBe([old.Path, "C:/two"]);
    }

    [Fact]
    public async Task Put_IgnoredValuesAndTheOldBoardPanel_AreReadOverTheStoredList()
    {
        var old = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1));
        var added = new ListedProject
        {
            Path = "C:/two",
            SharedFile = "C:/two/.kncode/settings.json",
            PersonalFile = "C:/two/.kncode/settings.local.json",
            Problem = "There is no C:/two/.kncode/settings.json.",
        };

        var built = NewController(old);
        Directory.CreateDirectory(built.Data.Path);
        File.WriteAllText(
            built.Data.SettingsFile,
            """{ "Board": { "Owner": "acme", "ProjectNumber": 1 } }""");

        var settings = Complete();
        settings.Computer.HomeRepositories = ["C:/two"];

        built.Store.SaveAsync(Arg.Any<ToolSettings>(), Arg.Any<CancellationToken>()).Returns(settings);
        built.Listed.WithList(Arg.Any<IReadOnlyList<string>>(), Arg.Any<IReadOnlyList<PickedBranch>>()).Returns([added]);
        built.Listed.Ignored.Returns([new IgnoredValue("Board", "C:/user/settings.json", "why")]);
        built.Listed.IgnoredIn(Arg.Any<IReadOnlyList<string>>(), Arg.Any<IReadOnlyList<PickedBranch>>())
            .Returns([new IgnoredValue("Boards", "C:/computer.json", "why")]);

        var result = await built.Controller.Put(settings, CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<SettingsView>();

        view.Ignored.Select(value => value.File).ShouldBe(["C:/computer.json"]);
        view.OldBoards.ShouldHaveSingleItem().Board.ShouldBe("acme #1");
    }

    [Fact]
    public async Task Branches_APathNotListed_AnswersBadRequest()
    {
        var built = NewController();

        var result = await built.Controller.Branches("C:/elsewhere", "", CancellationToken.None);

        result.Result.ShouldBeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task Branches_DefaultFirstAndMore_GivesTheList()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("owner/name", null));
        built.Files.HeadAsync("owner/name", null, Arg.Any<CancellationToken>())
            .Returns(new RepositoryHead("main", "abc"));
        built.Files.BranchesAsync("owner/name", "ma", Arg.Any<CancellationToken>())
            .Returns(new RepositoryBranches(["feature/map"], true));

        var result = await built.Controller.Branches("C:/one", "ma", CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<BranchesView>();

        view.DefaultBranch.ShouldBe("main");
        view.Branches.ShouldBe(["main", "feature/map"]);
        view.More.ShouldBeTrue();
    }

    [Fact]
    public async Task Branches_GitHubFails_Answers502()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("owner/name", null));
        built.Files.HeadAsync("owner/name", null, Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("GitHub is away."));

        var result = await built.Controller.Branches("C:/one", "", CancellationToken.None);

        var answer = result.Result.ShouldBeOfType<ObjectResult>();

        answer.StatusCode.ShouldBe(502);
    }

    [Fact]
    public async Task Put_NewPickOfAMissingBranch_IsRefusedAndSavesNothing()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = NewController(project);
        var settings = Complete();
        settings.Computer.HomeRepositories = ["C:/one"];
        settings.Computer.PickedBranches = [new PickedBranch { Path = "C:/one", Branch = "gone" }];
        var sentence = "gone is not a branch of owner/name on GitHub. Pick another branch.";
        built.Listed.ReadAsync(
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<IReadOnlyList<PickedBranch>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<PickedBranchRead>>(
                [new PickedBranchRead(Path.GetFullPath("C:/one"), "gone", "owner/name", "main", sentence, null)]));

        var result = await built.Controller.Put(settings, CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<BadRequestObjectResult>();

        refused.Value!.GetType().GetProperty("error")!.GetValue(refused.Value).ShouldBe(sentence);
        await built.Store.DidNotReceive().SaveAsync(Arg.Any<ToolSettings>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Put_NewPickGitHubCannotBeReached_Answers502()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = NewController(project);
        var settings = Complete();
        settings.Computer.HomeRepositories = ["C:/one"];
        settings.Computer.PickedBranches = [new PickedBranch { Path = "C:/one", Branch = "release" }];
        built.Listed.ReadAsync(
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<IReadOnlyList<PickedBranch>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<PickedBranchRead>>(
                [new PickedBranchRead(Path.GetFullPath("C:/one"), "release", "owner/name", null, null, "GitHub is away.")]));

        var result = await built.Controller.Put(settings, CancellationToken.None);

        result.Result.ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe(502);
        await built.Store.DidNotReceive().SaveAsync(Arg.Any<ToolSettings>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Put_PickEqualToTheDefaultBranch_StoresNoPick()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = NewController(project);
        var settings = Complete();
        settings.Computer.HomeRepositories = ["C:/one"];
        settings.Computer.PickedBranches = [new PickedBranch { Path = "C:/one", Branch = "main" }];
        built.Listed.ReadAsync(
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<IReadOnlyList<PickedBranch>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<PickedBranchRead>>(
                [new PickedBranchRead(Path.GetFullPath("C:/one"), "main", "owner/name", "main", null, null)]));
        built.Store.SaveAsync(Arg.Any<ToolSettings>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<ToolSettings>());
        built.Listed.WithList(
                Arg.Any<IReadOnlyList<string>>(), Arg.Any<IReadOnlyList<PickedBranch>>())
            .Returns([project]);
        built.Client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>())
            .Returns(Board("A project", "Ready"));

        await built.Controller.Put(settings, CancellationToken.None);

        await built.Store.Received(1).SaveAsync(
            Arg.Is<ToolSettings>(saved => saved.Computer.PickedBranches.Count == 0),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Put_AnUnchangedPickWhoseBranchWasDeleted_StillSaves()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = NewController(project);
        built.Store.Read().Returns(WithPicks(["C:/one"], ("C:/one", "gone")));
        AnswerReads(built, Read("C:/one", "gone", missing: true));
        SaveAsGiven(built, project);

        var result = await built.Controller.Put(WithPicks(["C:/one"], ("C:/one", "gone")), CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>();
        await built.Store.Received(1).SaveAsync(
            Arg.Is<ToolSettings>(saved => saved.Computer.PickedBranches.Single().Branch == "gone"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Put_NoListAndAStoredPickOfTheToolsCloneIsMissing_ARunOptionStillSaves()
    {
        var clone = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/clone");
        var built = NewController(clone);
        built.Store.Read().Returns(WithPicks([], ("C:/clone", "gone")));
        AnswerReads(built, Read("C:/clone", "gone", missing: true));
        SaveAsGiven(built, clone);

        var settings = WithPicks([], ("C:/clone", "gone"));
        settings.Runs.RunsAtOnce = 3;

        var result = await built.Controller.Put(settings, CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>();
        await built.Store.Received(1).SaveAsync(
            Arg.Is<ToolSettings>(saved =>
                saved.Runs.RunsAtOnce == 3 && saved.Computer.PickedBranches.Single().Branch == "gone"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Put_ARunOptionAndAnotherProjectsPickWhileAStoredPickIsMissing_SavesAndKeepsThatPick()
    {
        var one = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var two = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("beta", 2), "C:/two");
        var built = NewController(one, two);
        built.Store.Read().Returns(WithPicks(["C:/one", "C:/two"], ("C:/one", "gone")));
        AnswerReads(
            built,
            Read("C:/one", "gone", missing: true),
            Read("C:/two", "dev", missing: false));
        SaveAsGiven(built, one, two);

        var settings = WithPicks(["C:/one", "C:/two"], ("C:/one", "gone"), ("C:/two", "dev"));
        settings.Runs.RunsAtOnce = 3;

        var result = await built.Controller.Put(settings, CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>();
        await built.Store.Received(1).SaveAsync(
            Arg.Is<ToolSettings>(saved =>
                saved.Runs.RunsAtOnce == 3
                && saved.Computer.PickedBranches.Select(pick => pick.Branch).SequenceEqual(new[] { "gone", "dev" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Put_APickForACheckoutNotInTheList_IsDropped()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = NewController(project);
        SaveAsGiven(built, project);

        var result = await built.Controller.Put(
            WithPicks(["C:/one"], ("C:/two", "dev")),
            CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>();
        await built.Store.Received(1).SaveAsync(
            Arg.Is<ToolSettings>(saved => saved.Computer.PickedBranches.Count == 0),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Put_AProjectJustStored_ReadsItsProfileFromTheStoredProject()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = NewController();
        SaveAsGiven(built, project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository("acme/one", null));

        var result = await built.Controller.Put(WithPicks(["C:/one"]), CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>();
        await built.How.Received(1).ForProjectAsync(
            Arg.Is<ListedProject>(one => one.Path == "C:/one"),
            Arg.Any<ProjectRepository>(),
            "acme/one",
            Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
        await built.How.DidNotReceive().FindAsync(
            Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<int?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Get_AProjectReadFromGitHub_TheViewSaysWhereAndWhen()
    {
        var readAt = new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.Zero);
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one") with
        {
            Branch = "dev",
            DefaultBranch = "main",
            Commit = "0123456789",
            ReadFrom = ProjectReadFrom.GitHub,
            ReadAt = readAt,
            ReadProblem = "The last try to read it again failed: GitHub is away.",
        };
        var built = NewController(project);
        built.Client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>())
            .Returns(Board("A project", "Ready"));

        var only = (await Get(built.Controller)).Projects.ShouldHaveSingleItem();

        only.Branch.ShouldBe("dev");
        only.DefaultBranch.ShouldBe("main");
        only.Commit.ShouldBe("0123456789");
        only.ReadFrom.ShouldBe("GitHub");
        only.ReadAt.ShouldBe(readAt);
        only.ReadProblem.ShouldBe("The last try to read it again failed: GitHub is away.");
    }

    [Fact]
    public async Task Branches_AProjectWithNoRepository_AnswersBadRequestWithItsSentence()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = NewController(project);
        built.Listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository(null, "C:/one has no GitHub remote named origin, so its profiles cannot be read."));

        var result = await built.Controller.Branches("C:/one", "", CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<BadRequestObjectResult>();

        refused.Value!.GetType().GetProperty("error")!.GetValue(refused.Value).ShouldBe(
            "C:/one has no GitHub remote named origin, so its profiles cannot be read.");
        await built.Files.DidNotReceive().BranchesAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Get_RealProjectsWhoseBranchIsMissing_GivesTheSentenceAndChangesNoFileOrPick()
    {
        using var folder = new TempFolder();
        var checkout = Path.Combine(folder.Path, "one");
        Directory.CreateDirectory(Path.Combine(checkout, ".git"));
        var user = UserFolder.Resolve(Path.Combine(folder.Path, "user"));
        Directory.CreateDirectory(user.Path);
        var data = DataFolder.Resolve(Path.Combine(folder.Path, "data"));

        var computer = new ComputerOptions
        {
            Name = "computer",
            HomeRepositories = [checkout],
            PickedBranches = [new PickedBranch { Path = checkout, Branch = "gone" }],
        };
        File.WriteAllText(user.ComputerFile, "{ \"Computer\": { \"Name\": \"computer\" } }");
        var computerBytes = File.ReadAllBytes(user.ComputerFile);

        var files = new PretendRepositoryFiles
        {
            File = new RepositoryFile(
                """{ "Board": { "Owner": "acme", "ProjectNumber": 1 } }""", "blob", Unreadable: false),
        };
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        await copies.ReadAsync(checkout, "owner/name", "gone");
        files.Head = new RepositoryHead("main", null);

        var git = Substitute.For<IGitRunner>();
        git.TryRunAsync(checkout, Arg.Any<IReadOnlyList<string>>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, "https://github.com/owner/name.git", ""));
        var listed = new ListedProjects(
            new FixedOptions<ComputerOptions>(computer),
            new FixedOptions<HomeRepositoryOptions>(new HomeRepositoryOptions()),
            user,
            git,
            copies,
            Path.Combine(folder.Path, "no-clone"));

        var store = Substitute.For<ISettingsStore>();
        store.UserFilePath.Returns(user.SettingsFile);
        store.ComputerFilePath.Returns(user.ComputerFile);
        store.Read().Returns(new ToolSettings { Computer = computer, Runs = new RunOptions { RunsAtOnce = 2 } });

        var controller = new SettingsController(
            store,
            Substitute.For<IGitHubBoardClient>(),
            files,
            listed,
            new ProjectProfileReader(
                Substitute.For<IHowARunGoesSource>(),
                new ProfileLookup(files),
                Substitute.For<IRunProfileStore>()),
            Substitute.For<IRunProfileStore>(),
            new FirstStartMove(data, listed),
            new PersonalFileExclusion(git, NullLogger<PersonalFileExclusion>.Instance),
            data,
            NullLogger<SettingsController>.Instance);

        var view = await Get(controller);
        await copies.ReadsUnderWay;

        view.Projects.ShouldHaveSingleItem().BoardError.ShouldBe(
            "gone is not a branch of owner/name on GitHub. Pick another branch.");
        File.ReadAllBytes(user.ComputerFile).ShouldBe(computerBytes);
        computer.PickedBranches.ShouldHaveSingleItem().Branch.ShouldBe("gone");
        files.Heads.ShouldBe(2);
        await store.DidNotReceive().SaveAsync(Arg.Any<ToolSettings>(), Arg.Any<CancellationToken>());
    }

    private static async Task<SettingsView> Get(SettingsController controller)
    {
        var result = await controller.Get(CancellationToken.None);

        return result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<SettingsView>();
    }

    public void Dispose()
    {
        foreach (var folder in _folders)
        {
            folder.Dispose();
        }
    }

    private Built NewController(params ListedProject[] projects) => NewController(null, projects);

    private Built NewController(OwnRunProfiles? own, params ListedProject[] projects)
    {
        var folder = new TempFolder();

        _folders.Add(folder);

        var data = DataFolder.Resolve(Path.Combine(folder.Path, "data"));
        var user = UserFolder.Resolve(Path.Combine(folder.Path, "user"));
        Directory.CreateDirectory(user.Path);

        var store = Substitute.For<ISettingsStore>();
        store.UserFilePath.Returns(user.SettingsFile);
        store.ComputerFilePath.Returns(user.ComputerFile);
        store.Read().Returns(Complete());

        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Board("A project", "Ready"));
        var files = Substitute.For<IRepositoryFiles>();
        files.HeadAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new RepositoryHead("main", "abc1234"));
        files.FolderAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RepositoryFolderEntry>?>([]));

        var ownProfiles = Substitute.For<IRunProfileStore>();
        ownProfiles.Read().Returns(own ?? new OwnRunProfiles(user.SettingsFile, [], null, null));

        var howARunGoes = Substitute.For<IHowARunGoesSource>();
        howARunGoes.ForProjectAsync(
                Arg.Any<ListedProject>(),
                Arg.Any<ProjectRepository>(),
                Arg.Any<string>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Found("default")));

        var listed = Substitute.For<IListedProjects>();
        listed.All.Returns(projects);
        listed.WithList(Arg.Any<IReadOnlyList<string>>(), Arg.Any<IReadOnlyList<PickedBranch>>())
            .Returns(projects);
        listed.Ignored.Returns([]);
        listed.IgnoredIn(Arg.Any<IReadOnlyList<string>>(), Arg.Any<IReadOnlyList<PickedBranch>>())
            .Returns([]);
        listed.ToolClone.Returns((string?)null);
        listed.UsesToolClone.Returns(false);
        listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository(null, null));
        listed.ClashesIn(Arg.Any<IEnumerable<string>>(), Arg.Any<IReadOnlyList<PickedBranch>>()).Returns([]);
        listed.ReadAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<IReadOnlyList<PickedBranch>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<PickedBranchRead>>([]));

        var move = new FirstStartMove(data, listed);

        var git = Substitute.For<IGitRunner>();
        git.TryRunAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(1, "", ""));

        var exclusion = new PersonalFileExclusion(
            git,
            NullLogger<PersonalFileExclusion>.Instance);

        var controller = new SettingsController(
            store,
            client,
            files,
            listed,
            new ProjectProfileReader(howARunGoes, new ProfileLookup(files), ownProfiles),
            ownProfiles,
            move,
            exclusion,
            data,
            NullLogger<SettingsController>.Instance);

        return new Built(controller, client, store, listed, data, files, howARunGoes, ownProfiles);
    }

    private static HowARunGoesFound Found(
        string name,
        HowARunGoes? values = null,
        string? fallback = null,
        string? notice = null,
        IReadOnlyList<string>? unread = null,
        bool own = false) => new(
        new FoundProfile(
            own
                ? new ProfileUsed { Name = name, IsOwn = true }
                : new ProfileUsed { Name = name, Repository = "acme/one", Commit = "abc1234" },
            values ?? new HowARunGoes(),
            unread ?? []),
        fallback,
        notice,
        "C:/one/.kncode/settings.local.json");

    private static ToolSettings WithPicks(string[] paths, params (string Path, string Branch)[] picks)
    {
        var settings = Complete();
        settings.Computer.HomeRepositories = [.. paths];
        settings.Computer.PickedBranches =
            [.. picks.Select(pick => new PickedBranch { Path = pick.Path, Branch = pick.Branch })];

        return settings;
    }

    private static PickedBranchRead Read(string path, string branch, bool missing) =>
        new(
            Path.GetFullPath(path),
            branch,
            "owner/name",
            "main",
            missing ? $"{branch} is not a branch of owner/name on GitHub. Pick another branch." : null,
            null);

    private static void AnswerReads(Built built, params PickedBranchRead[] reads) =>
        built.Listed.ReadAsync(
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<IReadOnlyList<PickedBranch>>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<PickedBranchRead>>(reads));

    private static void SaveAsGiven(Built built, params ListedProject[] listed)
    {
        built.Store.SaveAsync(Arg.Any<ToolSettings>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<ToolSettings>());
        built.Listed.WithList(Arg.Any<IReadOnlyList<string>>(), Arg.Any<IReadOnlyList<PickedBranch>>())
            .Returns(listed);
        built.Client.GetBoardAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Board("A project", "Ready"));
    }

    private static ToolSettings Complete() => new()
    {
        Computer = new ComputerOptions { Name = "computer" },
        Runs = new RunOptions { RunsAtOnce = 2 },
    };

    private static ProjectBoard Board(string title, params string[] columns) => new()
    {
        ProjectId = "PVT_board",
        Title = title,
        Columns = [],
        FetchedAt = DateTimeOffset.UtcNow,
        StatusChoices = [.. columns.Select((name, at) => new BoardStatusOption($"option-{at}", name))],
    };

    private sealed record Built(
        SettingsController Controller,
        IGitHubBoardClient Client,
        ISettingsStore Store,
        IListedProjects Listed,
        DataFolder Data,
        IRepositoryFiles Files,
        IHowARunGoesSource How,
        IRunProfileStore Own);
}
