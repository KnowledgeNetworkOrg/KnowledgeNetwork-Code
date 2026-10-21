using KnowledgeNetwork.Api.Controllers;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs.PullRequestText;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Api.Controllers;

/// <summary>
/// The board API's own choices: which project a read asks for, and the catalogue it offers.
/// </summary>
public sealed class BoardControllerTests
{
    [Fact]
    public async Task Get_ProjectNamed_ReadsThatProject()
    {
        var board = new ProjectBoard { ProjectId = "PVT_other", Title = "Other", Columns = [], FetchedAt = DateTimeOffset.UtcNow };
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("PVT_other", Arg.Any<CancellationToken>()).Returns(board);
        var controller = Controller(client);

        var result = await controller.Get("PVT_other", CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBe(board);
        await client.Received(1).GetBoardAsync("PVT_other", Arg.Any<CancellationToken>());
        await client.DidNotReceive().GetBoardAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Get_NoProjectNamed_ReadsTheConfiguredBoard()
    {
        var board = new ProjectBoard { ProjectId = "PVT_board", Title = "Configured", Columns = [], FetchedAt = DateTimeOffset.UtcNow };
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>()).Returns(board);
        var controller = Controller(client);

        var result = await controller.Get(null, CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBe(board);
        await client.Received(1).GetBoardAsync("acme", 1, Arg.Any<CancellationToken>());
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

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBe(projects);
    }

    private static BoardController Controller(IGitHubBoardClient client)
    {
        var options = Substitute.For<IOptionsSnapshot<BoardOptions>>();
        options.Value.Returns(new BoardOptions { Owner = "acme", ProjectNumber = 1 });

        return new BoardController(
            client,
            Substitute.For<IBoardStatusWriter>(),
            Substitute.For<IGitHubIssueReader>(),
            Substitute.For<IPullRequestRunReader>(),
            options,
            NullLogger<BoardController>.Instance);
    }
}
