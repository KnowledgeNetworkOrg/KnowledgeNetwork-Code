using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.ChatTurns;

public sealed class ChatPlaceLineTests
{
    [Fact]
    public void Build_CardWithARun_NamesRepositoryNumberTitleRunAndState()
    {
        var run = RunBuilder.Usual()
            .Identified("a3f21b9c")
            .InRepository("Owner/Repo")
            .ForCard(7, "The card")
            .Build()
            .Starting(0);

        var line = Line(run).Build(ChatPlaces.Card("owner/repo", 7), null);

        line.ShouldNotBeNull();
        line.ShouldBe(
            "This chat is about card Owner/Repo#7, titled \"The card\". "
            + "Its latest run is a3f21b9c, which is working.");
    }

    [Fact]
    public void Build_CardWithSeveralRuns_UsesTheNewest()
    {
        var newest = RunBuilder.Usual()
            .Identified("newest01")
            .InRepository("owner/repo")
            .ForCard(7, "Newest")
            .Build();
        var oldest = RunBuilder.Usual()
            .Identified("oldest01")
            .InRepository("owner/repo")
            .ForCard(7, "Oldest")
            .Build();

        var line = Line(newest, oldest).Build(ChatPlaces.Card("owner/repo", 7), null);

        line.ShouldNotBeNull();
        line!.ShouldContain("newest01", Case.Sensitive);
        line.ShouldNotContain("oldest01", Case.Sensitive);
    }

    [Fact]
    public void Build_RunOfAnotherCardOrRepository_IsNotUsed()
    {
        var otherCard = RunBuilder.Usual()
            .Identified("card0008")
            .InRepository("owner/repo")
            .ForCard(8, "Another card")
            .Build();
        var otherRepository = RunBuilder.Usual()
            .Identified("repo0007")
            .InRepository("other/repo")
            .ForCard(7, "Another repository")
            .Build();

        var line = Line(otherCard, otherRepository).Build(ChatPlaces.Card("owner/repo", 7), null);

        line.ShouldBe("This chat is about card owner/repo#7. This computer holds no run for it.");
    }

    [Fact]
    public void Build_RepositoryDiffersOnlyInCase_FindsTheRun()
    {
        var run = RunBuilder.Usual()
            .Identified("a3f21b9c")
            .InRepository("Owner/Repo")
            .ForCard(7, "The card")
            .Build()
            .Starting(0);

        var line = Line(run).Build(ChatPlaces.Card("OWNER/REPO", 7), null);

        line.ShouldNotBeNull();
        line.ShouldContain("Owner/Repo#7", Case.Sensitive);
        line.ShouldContain("a3f21b9c", Case.Sensitive);
    }

    [Fact]
    public void Build_CardWithNoRun_UsesTheTitleThePageSent()
    {
        var line = Line().Build(ChatPlaces.Card("owner/repo", 7), "A card");

        line.ShouldBe(
            "This chat is about card owner/repo#7, titled \"A card\". "
            + "This computer holds no run for it.");
    }

    [Fact]
    public void Build_RunTitleBlank_UsesTheTitleThePageSent()
    {
        var run = RunBuilder.Usual()
            .Identified("a3f21b9c")
            .InRepository("owner/repo")
            .ForCard(7, "")
            .Build();

        var line = Line(run).Build(ChatPlaces.Card("owner/repo", 7), "Page title");

        line.ShouldBe(
            "This chat is about card owner/repo#7, titled \"Page title\". "
            + "Its latest run is a3f21b9c, which is queued.");
    }

    [Fact]
    public void Build_NoTitleAnywhere_LeavesTheTitleClauseOut()
    {
        var card = ChatPlaces.Card("owner/repo", 7);
        var run = RunBuilder.Usual()
            .Identified("a3f21b9c")
            .InRepository("owner/repo")
            .ForCard(7, "")
            .Build();

        Line().Build(card, null).ShouldBe(
            "This chat is about card owner/repo#7. This computer holds no run for it.");
        Line(run).Build(card, null).ShouldBe(
            "This chat is about card owner/repo#7. Its latest run is a3f21b9c, which is queued.");
    }

    [Fact]
    public void Build_TitleWithLineBreaksAndQuotes_BecomesOnePlainLine()
    {
        var run = RunBuilder.Usual()
            .Identified("a3f21b9c")
            .InRepository("Owner/Repo")
            .ForCard(7, "First\nsecond\t\"third\"")
            .Build()
            .Starting(0);

        var line = Line(run).Build(ChatPlaces.Card("owner/repo", 7), null);

        line.ShouldNotBeNull();
        line.ShouldBe(
            "This chat is about card Owner/Repo#7, titled \"First second 'third'\". "
            + "Its latest run is a3f21b9c, which is working.");
    }

    [Fact]
    public void Build_LongTitle_IsShortenedTo200Characters()
    {
        var run = RunBuilder.Usual()
            .Identified("a3f21b9c")
            .InRepository("Owner/Repo")
            .ForCard(7, new string('a', 300))
            .Build()
            .Starting(0);
        var title = new string('a', 200) + "…";

        var line = Line(run).Build(ChatPlaces.Card("owner/repo", 7), null);

        line.ShouldNotBeNull();
        line.ShouldBe(
            $"This chat is about card Owner/Repo#7, titled \"{title}\". "
            + "Its latest run is a3f21b9c, which is working.");
    }

    [Fact]
    public void Build_BoardPlace_ReturnsNull()
    {
        Line().Build(ChatPlaces.Board("owner", 3), "A board").ShouldBeNull();
    }

    [Fact]
    public void Build_Always_OnlyReadsTheRunList()
    {
        var coordinator = Substitute.For<IRunCoordinator>();

        coordinator.All().Returns([]);

        var line = new ChatPlaceLine(coordinator).Build(ChatPlaces.Card("owner/repo", 7), "A card");

        line.ShouldNotBeNull();
        coordinator.ShouldHaveReceivedNoCallsBut(nameof(IRunCoordinator.All));
    }

    private static ChatPlaceLine Line(params Run[] runs)
    {
        var coordinator = Substitute.For<IRunCoordinator>();

        coordinator.All().Returns(runs);

        return new ChatPlaceLine(coordinator);
    }
}
