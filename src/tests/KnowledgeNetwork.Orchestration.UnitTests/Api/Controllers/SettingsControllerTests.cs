using KnowledgeNetwork.Api.Controllers;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Settings;
using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Api.Controllers;

/// <summary>
/// What the settings page is told about each project: its board's title and columns, or why it has
/// none, and which saves are refused.
/// </summary>
public sealed class SettingsControllerTests
{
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

        built.Listed.ClashesIn(Arg.Any<IEnumerable<string>>()).Returns([sentence]);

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
        built.Listed.WithList(Arg.Any<IReadOnlyList<string>>()).Returns([old, added]);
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
        built.Listed.WithList(Arg.Any<IReadOnlyList<string>>()).Returns([added]);
        built.Listed.Ignored.Returns([new IgnoredValue("Board", "C:/user/settings.json", "why")]);
        built.Listed.IgnoredIn(Arg.Any<IReadOnlyList<string>>())
            .Returns([new IgnoredValue("Boards", "C:/computer.json", "why")]);

        var result = await built.Controller.Put(settings, CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<SettingsView>();

        view.Ignored.Select(value => value.File).ShouldBe(["C:/computer.json"]);
        view.OldBoards.ShouldHaveSingleItem().Board.ShouldBe("acme #1");
    }

    private static async Task<SettingsView> Get(SettingsController controller)
    {
        var result = await controller.Get(CancellationToken.None);

        return result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<SettingsView>();
    }

    private static Built NewController(params ListedProject[] projects)
    {
        var folder = new TempFolder();
        var data = DataFolder.Resolve(Path.Combine(folder.Path, "data"));
        var user = UserFolder.Resolve(Path.Combine(folder.Path, "user"));
        Directory.CreateDirectory(user.Path);

        var store = Substitute.For<ISettingsStore>();
        store.UserFilePath.Returns(user.SettingsFile);
        store.ComputerFilePath.Returns(user.ComputerFile);
        store.Read().Returns(Complete());

        var client = Substitute.For<IGitHubBoardClient>();

        var listed = Substitute.For<IListedProjects>();
        listed.All.Returns(projects);
        listed.Ignored.Returns([]);
        listed.ToolClone.Returns((string?)null);
        listed.UsesToolClone.Returns(false);
        listed.RepositoryAsync(Arg.Any<ListedProject>(), Arg.Any<CancellationToken>())
            .Returns(new ProjectRepository(null, null));
        listed.ClashesIn(Arg.Any<IEnumerable<string>>()).Returns([]);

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
            listed,
            move,
            exclusion,
            data,
            NullLogger<SettingsController>.Instance);

        return new Built(controller, client, store, listed, data);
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
        DataFolder Data);
}
