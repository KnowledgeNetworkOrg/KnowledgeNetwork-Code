using KnowledgeNetworkCode.Api.Controllers;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Api.Controllers;

/// <summary>
/// The board API's own choices: which project a read asks for, and the catalogue it offers.
/// </summary>
public sealed class BoardControllerTests
{
    [Fact]
    public async Task Get_NoProjectNamed_ReadsTheConfiguredBoardAndSaysItIsConfigured()
    {
        var board = new ProjectBoard { ProjectId = "PVT_board", Title = "Configured", Columns = [], FetchedAt = DateTimeOffset.UtcNow };
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>()).Returns(board);
        var controller = Controller(client);

        var result = await controller.Get(null, CancellationToken.None);

        var drawn = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ProjectBoard>();
        drawn.Configured.ShouldBeTrue();
        drawn.Owner.ShouldBe("acme");
        drawn.Number.ShouldBe(1);
        await client.Received(1).GetBoardAsync("acme", 1, Arg.Any<CancellationToken>());
        await client.DidNotReceive().ResolveProjectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Get_ConfiguredBoardNamedById_ReadsItAndSaysItIsConfigured()
    {
        var board = new ProjectBoard { ProjectId = "PVT_board", Title = "Configured", Columns = [], FetchedAt = DateTimeOffset.UtcNow };
        var client = Substitute.For<IGitHubBoardClient>();
        client.ResolveProjectAsync("PVT_board", Arg.Any<CancellationToken>())
            .Returns(new ProjectLocation("ACME", 1));
        client.GetBoardAsync("ACME", 1, Arg.Any<CancellationToken>()).Returns(board);
        var controller = Controller(client);

        var result = await controller.Get("PVT_board", CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ProjectBoard>().Configured.ShouldBeTrue();
        await client.Received(1).ResolveProjectAsync("PVT_board", Arg.Any<CancellationToken>());
        await client.Received(1).GetBoardAsync("ACME", 1, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Get_AnotherProjectNamed_ReadsItAndSaysItIsNotConfigured()
    {
        var board = new ProjectBoard { ProjectId = "PVT_other", Title = "Other", Columns = [], FetchedAt = DateTimeOffset.UtcNow };
        var client = Substitute.For<IGitHubBoardClient>();
        client.ResolveProjectAsync("PVT_other", Arg.Any<CancellationToken>())
            .Returns(new ProjectLocation("acme", 2));
        client.GetBoardAsync("acme", 2, Arg.Any<CancellationToken>()).Returns(board);
        var controller = Controller(client);

        var result = await controller.Get("PVT_other", CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ProjectBoard>().Configured.ShouldBeFalse();
        await client.Received(1).GetBoardAsync("acme", 2, Arg.Any<CancellationToken>());
        await client.DidNotReceive().GetBoardAsync("acme", 1, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Get_SameNumberUnderAnotherOwner_SaysItIsNotConfigured()
    {
        // The menu lists the viewer's own projects beside the owner's, so a number can repeat.
        var board = new ProjectBoard { ProjectId = "PVT_mine", Title = "Mine", Columns = [], FetchedAt = DateTimeOffset.UtcNow };
        var client = Substitute.For<IGitHubBoardClient>();
        client.ResolveProjectAsync("PVT_mine", Arg.Any<CancellationToken>())
            .Returns(new ProjectLocation("cookc", 1));
        client.GetBoardAsync("cookc", 1, Arg.Any<CancellationToken>()).Returns(board);
        var controller = Controller(client);

        var result = await controller.Get("PVT_mine", CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ProjectBoard>().Configured.ShouldBeFalse();
    }

    [Fact]
    public async Task Get_SecondListedBoardNamedById_SaysItIsConfigured()
    {
        var board = new ProjectBoard { ProjectId = "PVT_second", Title = "Second", Columns = [], FetchedAt = DateTimeOffset.UtcNow };
        var client = Substitute.For<IGitHubBoardClient>();
        client.ResolveProjectAsync("PVT_second", Arg.Any<CancellationToken>())
            .Returns(new ProjectLocation("Beta", 7));
        client.GetBoardAsync("Beta", 7, Arg.Any<CancellationToken>()).Returns(board);
        var controller = Controller(client, Entry("acme", 1), Entry("beta", 7));

        var result = await controller.Get("PVT_second", CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ProjectBoard>().Configured.ShouldBeTrue();
    }

    [Fact]
    public async Task Get_ProjectNotAmongTheListedBoards_SaysItIsNotConfigured()
    {
        var board = new ProjectBoard { ProjectId = "PVT_other", Title = "Other", Columns = [], FetchedAt = DateTimeOffset.UtcNow };
        var client = Substitute.For<IGitHubBoardClient>();
        client.ResolveProjectAsync("PVT_other", Arg.Any<CancellationToken>())
            .Returns(new ProjectLocation("beta", 8));
        client.GetBoardAsync("beta", 8, Arg.Any<CancellationToken>()).Returns(board);
        var controller = Controller(client, Entry("acme", 1), Entry("beta", 7));

        var result = await controller.Get("PVT_other", CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ProjectBoard>().Configured.ShouldBeFalse();
    }

    [Fact]
    public async Task GetProjects_Always_ReturnsTheCatalogue()
    {
        ProjectSummary[] projects =
        [
            new() { Id = "PVT_owner", Title = "Owner board", Owner = "acme", Open = 2 },
            new() { Id = "PVT_viewer", Title = "My board", Owner = "cookc", Open = 0 },
        ];
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetProjectsAsync("acme", Arg.Any<CancellationToken>()).Returns(projects);
        var controller = Controller(client);

        var result = await controller.GetProjects(CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IEnumerable<ProjectSummary>>()
            .ShouldBe(projects);
    }

    [Fact]
    public async Task GetProjects_SeveralListedBoards_AsksForEachOwnerOnceAndDropsAProjectSeenTwice()
    {
        // The viewer's own projects come with every owner's read, so the same project turns up twice.
        ProjectSummary mine = new() { Id = "PVT_viewer", Title = "My board", Owner = "cookc", Open = 0 };
        ProjectSummary acme = new() { Id = "PVT_acme", Title = "Acme", Owner = "acme", Open = 1 };
        ProjectSummary beta = new() { Id = "PVT_beta", Title = "Beta", Owner = "beta", Open = 3 };
        var client = Substitute.For<IGitHubBoardClient>();
        ProjectSummary[] fromAcme = [acme, mine];
        ProjectSummary[] fromBeta = [beta, mine];
        client.GetProjectsAsync("acme", Arg.Any<CancellationToken>()).Returns(fromAcme);
        client.GetProjectsAsync("beta", Arg.Any<CancellationToken>()).Returns(fromBeta);
        var controller = Controller(client, Entry("acme", 1), Entry("beta", 7), Entry(" ACME ", 4));

        var result = await controller.GetProjects(CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IEnumerable<ProjectSummary>>()
            .ShouldBe([acme, mine, beta]);
        await client.Received(1).GetProjectsAsync("acme", Arg.Any<CancellationToken>());
        await client.Received(1).GetProjectsAsync("beta", Arg.Any<CancellationToken>());
        await client.DidNotReceive().GetProjectsAsync("ACME", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetProjects_OneOwnerFails_AnswersWithWhatTheOtherGave()
    {
        ProjectSummary beta = new() { Id = "PVT_beta", Title = "Beta", Owner = "beta", Open = 3 };
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetProjectsAsync("acme", Arg.Any<CancellationToken>()).ThrowsAsync(new GitHubCliException("no access"));
        ProjectSummary[] fromBeta = [beta];
        client.GetProjectsAsync("beta", Arg.Any<CancellationToken>()).Returns(fromBeta);
        var controller = Controller(client, Entry("acme", 1), Entry("beta", 7));

        var result = await controller.GetProjects(CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IEnumerable<ProjectSummary>>()
            .ShouldBe(fromBeta);
    }

    [Fact]
    public async Task GetProjects_EveryOwnerFails_AnswersBadGatewayWithTheFirstError()
    {
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetProjectsAsync("acme", Arg.Any<CancellationToken>()).ThrowsAsync(new GitHubCliException("first"));
        client.GetProjectsAsync("beta", Arg.Any<CancellationToken>()).ThrowsAsync(new GitHubCliException("second"));
        var controller = Controller(client, Entry("acme", 1), Entry("beta", 7));

        var result = await controller.GetProjects(CancellationToken.None);

        var answer = result.Result.ShouldBeOfType<ObjectResult>();

        answer.StatusCode.ShouldBe(502);
        answer.Value!.GetType().GetProperty("error")!.GetValue(answer.Value).ShouldBe("first");
    }

    [Fact]
    public void GetConfig_SeveralListedBoards_GivesTheFirst()
    {
        var controller = Controller(Substitute.For<IGitHubBoardClient>(), Entry("acme", 1), Entry("beta", 7));

        var value = controller.GetConfig().Result.ShouldBeOfType<OkObjectResult>().Value.ShouldNotBeNull();

        value.GetType().GetProperty("Owner")!.GetValue(value).ShouldBe("acme");
        value.GetType().GetProperty("ProjectNumber")!.GetValue(value).ShouldBe(1);
    }

    [Fact]
    public async Task Get_RefusingProjectsBoard_IsDrawnNotConfiguredWithTheSentence()
    {
        var sentence = "gone is not a branch of owner/name on GitHub. Pick another branch.";
        var client = Substitute.For<IGitHubBoardClient>();
        client.ResolveProjectAsync("PVT_board", Arg.Any<CancellationToken>())
            .Returns(new ProjectLocation("acme", 1));
        client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>()).Returns(Board());
        var controller = ControllerWith(client, BoardList(Refusing("acme", 1, sentence)));

        var result = await controller.Get("PVT_board", CancellationToken.None);

        var board = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ProjectBoard>();

        board.Configured.ShouldBeFalse();
        board.SettingsRefusal.ShouldBe(sentence);
    }

    [Fact]
    public async Task Get_RefusingProjectsBoardIsAlsoTheShippedBoard_IsNotConfigured()
    {
        var sentence = "gone is not a branch of owner/name on GitHub. Pick another branch.";
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>()).Returns(Board());
        var boards = new ListedBoards(
            new FixedListedProjects([Refusing("acme", 1, sentence)]),
            new BoardOptions { Owner = "acme", ProjectNumber = 1 });
        var controller = ControllerWith(client, boards);

        var result = await controller.Get(null, CancellationToken.None);

        var board = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ProjectBoard>();

        board.Configured.ShouldBeFalse();
        board.SettingsRefusal.ShouldBe(sentence);
    }

    [Fact]
    public async Task Get_AHealthyBoard_SettingsRefusalIsNull()
    {
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>()).Returns(Board());
        var controller = Controller(client);

        var result = await controller.Get(null, CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ProjectBoard>()
            .SettingsRefusal.ShouldBeNull();
    }

    [Fact]
    public async Task Get_BoardNotFound_Returns404WithItsSentence()
    {
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ProjectBoardNotFoundException("no such project"));
        var controller = Controller(client);

        var result = await controller.Get(null, CancellationToken.None);

        var answer = result.Result.ShouldBeOfType<NotFoundObjectResult>();

        answer.Value!.GetType().GetProperty("error")!.GetValue(answer.Value).ShouldBe("no such project");
    }

    [Fact]
    public async Task Get_GitHubFails_Returns502WithItsSentence()
    {
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("no access"));
        var controller = Controller(client);

        var result = await controller.Get(null, CancellationToken.None);

        var answer = result.Result.ShouldBeOfType<ObjectResult>();

        answer.StatusCode.ShouldBe(502);
        answer.Value!.GetType().GetProperty("error")!.GetValue(answer.Value).ShouldBe("no access");
    }

    [Fact]
    public async Task GetProjects_ARefusingProject_StillAsksForItsOwner()
    {
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetProjectsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns([]);
        var controller = ControllerWith(
            client,
            BoardList(Refusing("acme", 1, "gone is not a branch of owner/name on GitHub. Pick another branch.")));

        await controller.GetProjects(CancellationToken.None);

        await client.Received(1).GetProjectsAsync("acme", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetRemoteRuns_TwoRepositories_ReturnsWhatTheReaderGave()
    {
        RemoteRun[] runs =
        [
            new()
            {
                Repository = "acme/shop",
                Card = 12,
                PullRequest = 40,
                Url = "https://github.com/acme/shop/pull/40",
                Draft = true,
                Closed = false,
                Branch = "run/12-query-string",
                UpdatedAt = DateTimeOffset.Parse("2026-11-01T10:00:00Z"),
                State = "under-way",
            },
        ];
        var reader = Substitute.For<IRemoteRunReader>();
        reader.ReadAsync(
                Arg.Is<IReadOnlyList<string>>(repositories =>
                    repositories.SequenceEqual(new[] { "acme/shop", "acme/lib" })),
                Arg.Any<CancellationToken>())
            .Returns(runs);
        var controller = ControllerWith(
            Substitute.For<IGitHubBoardClient>(),
            BoardList(),
            reader);

        var result = await controller.GetRemoteRuns(["acme/shop", "acme/lib"], CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<RemoteRun>>()
            .ShouldBe(runs);
    }

    [Fact]
    public async Task GetRemoteRuns_GitHubFails_Returns502WithItsSentence()
    {
        var reader = Substitute.For<IRemoteRunReader>();
        reader.ReadAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<RemoteRun>>(new GitHubCliException("no access")));
        var controller = ControllerWith(
            Substitute.For<IGitHubBoardClient>(),
            BoardList(),
            reader);

        var result = await controller.GetRemoteRuns(["acme/shop"], CancellationToken.None);

        var answer = result.Result.ShouldBeOfType<ObjectResult>();

        answer.StatusCode.ShouldBe(502);
        answer.Value!.GetType().GetProperty("error")!.GetValue(answer.Value).ShouldBe("no access");
    }

    [Fact]
    public async Task GetRemoteRuns_NoRepository_AsksNothing()
    {
        var reader = Substitute.For<IRemoteRunReader>();
        var controller = ControllerWith(
            Substitute.For<IGitHubBoardClient>(),
            BoardList(),
            reader);

        var result = await controller.GetRemoteRuns([], CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<RemoteRun>>()
            .ShouldBeEmpty();
        await reader.DidNotReceive().ReadAsync(
            Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetRemoteRuns_RepositoryNotOwnerSlashName_IsLeftOut()
    {
        var reader = Substitute.For<IRemoteRunReader>();
        reader.ReadAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<RemoteRun>());
        var controller = ControllerWith(
            Substitute.For<IGitHubBoardClient>(),
            BoardList(),
            reader);

        await controller.GetRemoteRuns(
            ["not-a-repository", "acme/shop/extra", " acme/shop", "acme/shop"],
            CancellationToken.None);

        await reader.Received(1).ReadAsync(
            Arg.Is<IReadOnlyList<string>>(repositories => repositories.SequenceEqual(new[] { "acme/shop" })),
            Arg.Any<CancellationToken>());
    }

    private static ProjectBoard Board() => new()
    {
        ProjectId = "PVT_board",
        Title = "Board",
        Columns = [],
        FetchedAt = DateTimeOffset.UtcNow,
    };

    private static ListedProject Refusing(string owner, int number, string sentence) => new()
    {
        Path = $@"C:\projects\{owner}-{number}",
        SharedFile = "owner/name at gone: .kncode/settings.json",
        PersonalFile = @"C:\projects\.kncode\settings.local.json",
        Problem = sentence,
        MissingBranch = "gone",
        EarlierBoard = new ProjectKey(owner, number),
    };

    private static ListedBoards BoardList(params ListedProject[] projects) =>
        new(new FixedListedProjects(projects), new BoardOptions());

    private static BoardEntry Entry(string owner, int number) => ListedBoardsBuilder.Entry(owner, number);

    private static BoardController Controller(IGitHubBoardClient client, params BoardEntry[] listed) =>
        ControllerWith(
            client,
            ListedBoardsBuilder.Listing(listed.Length == 0 ? new[] { Entry("acme", 1) } : listed));

    private static BoardController ControllerWith(
        IGitHubBoardClient client,
        ListedBoards boards,
        IRemoteRunReader? remote = null) =>
        new(
            client,
            Substitute.For<IBoardStatusWriter>(),
            Substitute.For<IGitHubIssueReader>(),
            Substitute.For<IPullRequestRunReader>(),
            remote ?? Substitute.For<IRemoteRunReader>(),
            boards,
            new BoardReader(client, boards),
            NullLogger<BoardController>.Instance);
}
