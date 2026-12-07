using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Settings;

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

    [Fact]
    public void RefusalFor_TheRefusingProjectsEarlierBoard_GivesItsSentence()
    {
        var refusing = Refusing("acme", 1);
        var boards = RefusingBoards(refusing);

        boards.RefusalFor("acme", 1).ShouldBe(refusing.Problem);
    }

    [Fact]
    public void RefusalFor_AnotherBoard_GivesNull()
    {
        var boards = RefusingBoards(Refusing("acme", 1));

        boards.RefusalFor("acme", 2).ShouldBeNull();
    }

    [Fact]
    public void RefusalFor_AHealthyProjectNamesTheSameBoard_GivesNull()
    {
        var refusing = Refusing("acme", 1);
        var healthy = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1));
        var boards = new ListedBoards(new FixedListedProjects(refusing, healthy), new BoardOptions());

        boards.RefusalFor("acme", 1).ShouldBeNull();
    }

    [Fact]
    public void AnyRefusing_OneRefusingProject_IsTrue()
    {
        RefusingBoards(Refusing("acme", 1)).AnyRefusing.ShouldBeTrue();
    }

    [Fact]
    public void AnyRefusing_NoRefusingProject_IsFalse()
    {
        new ListedBoards(
            new FixedListedProjects(ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1))),
            new BoardOptions()).AnyRefusing.ShouldBeFalse();
    }

    [Fact]
    public void Owners_ARefusingProject_KeepsItsEarlierBoardsOwner()
    {
        RefusingBoards(Refusing("acme", 1)).Owners.ShouldContain("acme");
    }

    [Fact]
    public void All_ARefusingProject_DoesNotListItsEarlierBoard()
    {
        var boards = RefusingBoards(Refusing("acme", 1));

        boards.All.ShouldNotContain(entry => entry.Board.IsSameBoard("acme", 1));
        boards.Find("acme", 1).ShouldBeNull();
    }

    private static ListedBoards RefusingBoards(params ListedProject[] projects) =>
        new(new FixedListedProjects(projects), new BoardOptions());

    private static ListedProject Refusing(string owner, int number) => new()
    {
        Path = $@"C:\projects\{owner}-{number}",
        SharedFile = "owner/name at gone: .kncode/settings.json",
        PersonalFile = @"C:\projects\.kncode\settings.local.json",
        Problem = $"gone is not a branch of owner/name on GitHub. Pick another branch.",
        MissingBranch = "gone",
        EarlierBoard = new ProjectKey(owner, number),
    };
}
