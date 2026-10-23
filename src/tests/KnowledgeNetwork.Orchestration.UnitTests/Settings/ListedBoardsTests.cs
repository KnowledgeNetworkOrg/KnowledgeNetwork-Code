using KnowledgeNetwork.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Settings;

/// <summary>
/// Which boards the settings list, read the way the tool reads them: a shipped file, the person's
/// file over it, and a reload when the person saves.
/// </summary>
/// <remarks>
/// Real configuration rather than fixed options, because the rule that matters is what the layers
/// and the binder do to a list: a file from before the list, an empty array, and an entry removed
/// on reload are all things only the real binding can get wrong.
/// </remarks>
public sealed class ListedBoardsTests
{
    private const string TwoBoards = """
        {
          "Boards": [
            { "Board": { "Owner": "a", "ProjectNumber": 2 }, "StatusMapping": { "RunStarted": "A" } },
            { "Board": { "Owner": "b", "ProjectNumber": 3 }, "StatusMapping": { "RunStarted": "B" } }
          ]
        }
        """;

    [Fact]
    public void All_FileHasOnlyBoardAndStatusMapping_ListsThemAsOneBoard()
    {
        using var configured = new ConfiguredListedBoards(
            """{ "Board": { "Owner": "mine", "ProjectNumber": 9 }, "StatusMapping": { "RunStarted": "Doing" } }""");

        var only = configured.Boards.All.ShouldHaveSingleItem();

        (only.Board.Owner, only.Board.ProjectNumber, only.StatusMapping.RunStarted).ShouldBe(("mine", 9, "Doing"));
    }

    [Fact]
    public void All_FileHasBoards_IgnoresALeftoverBoard()
    {
        using var configured = new ConfiguredListedBoards(
            """
            {
              "Board": { "Owner": "old", "ProjectNumber": 1 },
              "StatusMapping": { "RunStarted": "Old" },
              "Boards": [
                { "Board": { "Owner": "a", "ProjectNumber": 2 }, "StatusMapping": { "RunStarted": "A" } },
                { "Board": { "Owner": "b", "ProjectNumber": 3 }, "StatusMapping": {} }
              ]
            }
            """);

        configured.Boards.All
            .Select(entry => (entry.Board.Owner, entry.Board.ProjectNumber, entry.StatusMapping.RunStarted))
            .ShouldBe([("a", 2, "A"), ("b", 3, null)]);
    }

    [Fact]
    public void All_BoardsIsAnEmptyArray_FallsBackToBoard()
    {
        // An empty array binds the same as a missing one, so emptiness is the only test there is.
        using var configured = new ConfiguredListedBoards(
            """{ "Boards": [], "Board": { "Owner": "mine", "ProjectNumber": 9 } }""");

        var only = configured.Boards.All.ShouldHaveSingleItem();

        (only.Board.Owner, only.Board.ProjectNumber).ShouldBe(("mine", 9));
    }

    [Fact]
    public void All_NoSettingsFile_ListsTheShippedBoardWithAnEmptyMapping()
    {
        using var configured = new ConfiguredListedBoards(null);

        var only = configured.Boards.All.ShouldHaveSingleItem();

        (only.Board.Owner, only.Board.ProjectNumber).ShouldBe(("shipped", 5));
        only.StatusMapping.All().ShouldAllBe(moment => moment.Status == null);
    }

    [Fact]
    public void All_FileRewrittenFromTwoBoardsToOne_ListsOnlyTheOne()
    {
        // The reload replaces the file's data, so an entry removed from the file is gone after it
        // rather than left behind at its index.
        using var configured = new ConfiguredListedBoards(TwoBoards);

        configured.Boards.All.Count.ShouldBe(2);

        configured.Rewrite(
            """{ "Boards": [ { "Board": { "Owner": "b", "ProjectNumber": 3 }, "StatusMapping": { "RunStarted": "B" } } ] }""");

        var only = configured.Boards.All.ShouldHaveSingleItem();

        (only.Board.Owner, only.Board.ProjectNumber, only.StatusMapping.RunStarted).ShouldBe(("b", 3, "B"));
    }

    [Fact]
    public void First_SeveralBoardsListed_IsTheFirstListed()
    {
        using var configured = new ConfiguredListedBoards(TwoBoards);

        configured.Boards.First.Board.Owner.ShouldBe("a");
    }

    [Theory]
    [InlineData("b", 3)]
    [InlineData("  B ", 3)]
    public void Find_SecondBoardWhateverTheCaseAndSpaces_GivesItsEntry(string owner, int number)
    {
        using var configured = new ConfiguredListedBoards(TwoBoards);

        configured.Boards.Find(owner, number)!.StatusMapping.RunStarted.ShouldBe("B");
    }

    [Theory]
    [InlineData("b", 2)]
    [InlineData("c", 3)]
    public void Find_BoardNotListed_GivesNull(string owner, int number)
    {
        using var configured = new ConfiguredListedBoards(TwoBoards);

        configured.Boards.Find(owner, number).ShouldBeNull();
    }
}
