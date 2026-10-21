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
    public async Task Get_NoProjectNamed_ReadsTheConfiguredBoardAndSaysItIsConfigured()
    {
        var board = new ProjectBoard { ProjectId = "PVT_board", Title = "Configured", Columns = [], FetchedAt = DateTimeOffset.UtcNow };
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>()).Returns(board);
        var controller = Controller(client);

        var result = await controller.Get(null, CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ProjectBoard>().Configured.ShouldBeTrue();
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
