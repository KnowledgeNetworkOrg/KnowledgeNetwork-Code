using KnowledgeNetwork.Api.Controllers;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Api.Controllers;

/// <summary>
/// What the settings page is told about each listed board: its columns, or why it cannot be read.
/// </summary>
public sealed class SettingsControllerTests
{
    [Fact]
    public async Task Get_TwoBoardsOneUnreadable_GivesEachItsOwnReadInListOrder()
    {
        var store = Substitute.For<ISettingsStore>();
        store.FilePath.Returns("C:/kn/settings.json");
        store.Read().Returns(new ToolSettings
        {
            Boards =
            [
                ListedBoardsBuilder.Entry("acme", 1, new StatusMappingOptions { PullRequestOpened = "Removed" }),
                ListedBoardsBuilder.Entry("beta", 2),
            ],
        });

        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 1, Arg.Any<CancellationToken>()).Returns(Board("Ready", "In progress"));
        client.GetBoardAsync("beta", 2, Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("beta cannot be reached"));
        var controller = new SettingsController(store, client, NullLogger<SettingsController>.Instance);

        var result = await controller.Get(CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<SettingsView>();

        view.Boards.Count.ShouldBe(2);
        view.Boards[0].AvailableStatuses.ShouldBe(["Ready", "In progress"]);
        view.Boards[0].BoardError.ShouldBeNull();
        view.Boards[0].MissingStatuses.Select(missing => missing.Status).ShouldBe(["Removed"]);
        view.Boards[1].AvailableStatuses.ShouldBeEmpty();
        view.Boards[1].BoardError.ShouldBe("beta cannot be reached");
        view.Boards[1].MissingStatuses.ShouldBeEmpty();
    }

    [Fact]
    public async Task Get_EveryReviewLevel_ServesWhatTheSecondReviewerDoes()
    {
        var store = Substitute.For<ISettingsStore>();
        store.FilePath.Returns("C:/kn/settings.json");
        store.Read().Returns(new ToolSettings());
        var controller = new SettingsController(
            store,
            Substitute.For<IGitHubBoardClient>(),
            NullLogger<SettingsController>.Instance);

        var result = await controller.Get(CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<SettingsView>();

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
    public async Task Put_SameBoardListedTwice_AnswersBadRequestAndSavesNothing()
    {
        var store = Substitute.For<ISettingsStore>();
        var controller = new SettingsController(
            store,
            Substitute.For<IGitHubBoardClient>(),
            NullLogger<SettingsController>.Instance);

        var result = await controller.Put(
            new ToolSettings
            {
                Boards = [ListedBoardsBuilder.Entry("acme", 1), ListedBoardsBuilder.Entry(" ACME", 1)],
            },
            CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<BadRequestObjectResult>();

        refused.Value!.GetType().GetProperty("error")!.GetValue(refused.Value).ShouldBe(
            "acme #1 is listed twice. Each board can be listed once, because each has one column mapping.");
        await store.DidNotReceive().SaveAsync(Arg.Any<ToolSettings>(), Arg.Any<CancellationToken>());
    }

    private static ProjectBoard Board(params string[] columns) => new()
    {
        ProjectId = "PVT_board",
        Title = "A project",
        Columns = [],
        FetchedAt = DateTimeOffset.UtcNow,
        StatusChoices = [.. columns.Select((name, at) => new BoardStatusOption($"option-{at}", name))],
    };
}
