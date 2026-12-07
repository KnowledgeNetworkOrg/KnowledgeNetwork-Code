using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.GitHub;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.GitHub;

/// <summary>Finding the board a card is on, and keeping only what GitHub answered.</summary>
public sealed class CardBoardsTests
{
    [Fact]
    public async Task OfAsync_AKnownCard_GivesItsProjectAndBoard()
    {
        var writer = new PretendBoardWriter();
        var client = Substitute.For<IGitHubBoardClient>();
        client.ResolveProjectAsync(PretendBoardWriter.UsualProject, Arg.Any<CancellationToken>())
            .Returns(new ProjectLocation("acme", 1));
        var cards = new CardBoards(writer, client);

        var card = await cards.OfAsync("PVTI_card");

        card.ShouldNotBeNull();
        card.ProjectId.ShouldBe(PretendBoardWriter.UsualProject);
        card.Owner.ShouldBe("acme");
        card.Number.ShouldBe(1);
    }

    [Fact]
    public async Task OfAsync_GitHubHasNoCard_GivesNull()
    {
        var writer = new PretendBoardWriter();
        writer.Projects["PVTI_card"] = null;
        var cards = new CardBoards(writer, Substitute.For<IGitHubBoardClient>());

        (await cards.OfAsync("PVTI_card")).ShouldBeNull();
    }

    [Fact]
    public async Task OfAsync_SuccessfulRead_IsKept()
    {
        var writer = new PretendBoardWriter();
        var client = Substitute.For<IGitHubBoardClient>();
        client.ResolveProjectAsync(PretendBoardWriter.UsualProject, Arg.Any<CancellationToken>())
            .Returns(new ProjectLocation("acme", 1));
        var cards = new CardBoards(writer, client);

        await cards.OfAsync("PVTI_one");
        await cards.OfAsync("PVTI_two");

        await client.Received(1)
            .ResolveProjectAsync(PretendBoardWriter.UsualProject, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OfAsync_AFailedRead_IsNotKept()
    {
        var writer = new PretendBoardWriter();
        var client = Substitute.For<IGitHubBoardClient>();
        client.ResolveProjectAsync(PretendBoardWriter.UsualProject, Arg.Any<CancellationToken>())
            .Returns(
                _ => throw new GitHubCliException("GitHub is away."),
                _ => new ProjectLocation("acme", 1));
        var cards = new CardBoards(writer, client);

        await Should.ThrowAsync<GitHubCliException>(() => cards.OfAsync("PVTI_card"));
        var card = await cards.OfAsync("PVTI_card");

        card!.Owner.ShouldBe("acme");
        await client.Received(2)
            .ResolveProjectAsync(PretendBoardWriter.UsualProject, Arg.Any<CancellationToken>());
    }
}
