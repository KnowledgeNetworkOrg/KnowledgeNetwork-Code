using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Settings;

/// <summary>Which projects' boards the tool treats as listed, and in what order.</summary>
public sealed class ListedBoardsTests
{
    [Fact]
    public void All_TwoProjectsWithBoards_ListsThemInProjectOrder()
    {
        var boards = new ListedBoards(
            new FixedListedProjects(
                ListedBoardsBuilder.Project(
                    ListedBoardsBuilder.Entry("a", 2, new StatusMappingOptions { RunStarted = "A" })),
                ListedBoardsBuilder.Project(
                    ListedBoardsBuilder.Entry("b", 3, new StatusMappingOptions { RunStarted = "B" }))),
            new BoardOptions());

        boards.All
            .Select(entry => (entry.Board.Owner, entry.Board.ProjectNumber, entry.StatusMapping.RunStarted))
            .ShouldBe([("a", 2, "A"), ("b", 3, "B")]);
    }

    [Fact]
    public void All_ProjectWithoutAKey_IsLeftOut()
    {
        var leftOut = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("b", 3)) with
        {
            Key = null,
            Clash = "b #3 is named twice.",
        };

        var boards = new ListedBoards(
            new FixedListedProjects(ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("a", 2)), leftOut),
            new BoardOptions());

        boards.All.Select(entry => entry.Board.Owner).ShouldBe(["a"]);
    }

    [Fact]
    public void All_NoProjectGivesABoard_ListsTheShippedBoardWithAnEmptyMapping()
    {
        var boards = new ListedBoards(
            new FixedListedProjects(),
            new BoardOptions { Owner = "shipped", ProjectNumber = 5 });

        var only = boards.All.ShouldHaveSingleItem();

        (only.Board.Owner, only.Board.ProjectNumber).ShouldBe(("shipped", 5));
        only.StatusMapping.All().ShouldAllBe(moment => moment.Status == null);
    }

    [Fact]
    public void First_SeveralBoardsListed_IsTheFirstProject()
    {
        var boards = new ListedBoards(
            new FixedListedProjects(
                ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("a", 2)),
                ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("b", 3))),
            new BoardOptions());

        boards.First.Board.Owner.ShouldBe("a");
    }

    [Theory]
    [InlineData("b", 3)]
    [InlineData("  B ", 3)]
    public void Find_SecondBoardWhateverTheCaseAndSpaces_GivesItsEntry(string owner, int number)
    {
        var boards = new ListedBoards(
            new FixedListedProjects(
                ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("a", 2)),
                ListedBoardsBuilder.Project(
                    ListedBoardsBuilder.Entry("b", 3, new StatusMappingOptions { RunStarted = "B" }))),
            new BoardOptions());

        boards.Find(owner, number)!.StatusMapping.RunStarted.ShouldBe("B");
    }

    [Theory]
    [InlineData("b", 2)]
    [InlineData("c", 3)]
    public void Find_BoardNotListed_GivesNull(string owner, int number)
    {
        var boards = new ListedBoards(
            new FixedListedProjects(ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("a", 2))),
            new BoardOptions());

        boards.Find(owner, number).ShouldBeNull();
    }
}
