using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Commands;

public sealed class HowIsTheBoardGoingTests
{
    private static readonly Caller Caller = new("caller-1", "The caller");

    [Theory]
    [InlineData("acme")]
    [InlineData("acme/")]
    [InlineData("/5")]
    [InlineData("acme/0")]
    [InlineData("acme/-1")]
    [InlineData("acme/+5")]
    [InlineData("acme/5/6")]
    [InlineData("acme/ 5")]
    [InlineData("ac me/5")]
    [InlineData("acme/five")]
    [InlineData("acme/5.0")]
    [InlineData("acme/99999999999")]
    public async Task RunAsync_BoardNotOwnerSlashNumber_RefusesAsWrongInput(string text)
    {
        var client = Substitute.For<IGitHubBoardClient>();
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 5));

        var answer = await Ask(client, boards, text, named: true);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.WrongInput);
        answer.Refusal.Sentence.ShouldContain(text);
        answer.Refusal.Sentence.ShouldNotContain("GitHub", Case.Insensitive);
        client.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RunAsync_BoardLeftOutOrBlank_ReadsTheFirstListedBoard(string? text)
    {
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>()).Returns(Healthy());
        var boards = ListedBoardsBuilder.Listing(
            ListedBoardsBuilder.Entry("acme", 5),
            ListedBoardsBuilder.Entry("beta", 7));

        var answer = text is null
            ? await Ask(client, boards)
            : await Ask(client, boards, text, named: true);

        var facts = answer.Facts.ShouldBeOfType<BoardProgress>();

        facts.Owner.ShouldBe("acme");
        facts.Number.ShouldBe(5);
        await client.Received(1).GetBoardAsync("acme", 5, Arg.Any<CancellationToken>());
        await client.DidNotReceive().GetBoardAsync("beta", 7, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_BoardInOtherCaseWithSpaces_ReadsTheListedBoardAsWritten()
    {
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("BETA", 7, Arg.Any<CancellationToken>()).Returns(Healthy());
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("beta", 7));

        var answer = await Ask(client, boards, " BETA/7 ", named: true);

        var facts = answer.Facts.ShouldBeOfType<BoardProgress>();

        facts.Owner.ShouldBe("BETA");
        facts.Number.ShouldBe(7);
        await client.Received(1).GetBoardAsync("BETA", 7, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("gamma/9")]
    [InlineData("acme/6")]
    [InlineData("other/5")]
    public async Task RunAsync_BoardNotListed_RefusesAsNoSuchThingNamingTheListedBoards(string text)
    {
        var client = Substitute.For<IGitHubBoardClient>();
        var boards = ListedBoardsBuilder.Listing(
            ListedBoardsBuilder.Entry("acme", 5),
            ListedBoardsBuilder.Entry("beta", 7));

        var answer = await Ask(client, boards, text, named: true);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain(text);
        answer.Refusal.Sentence.ShouldContain("acme/5");
        answer.Refusal.Sentence.ShouldContain("beta/7");
        answer.Refusal.Sentence.ShouldNotContain("GitHub", Case.Insensitive);
        client.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_NoProjectListsABoard_ReadsTheShippedBoardAndNoOther()
    {
        var boards = new ListedBoards(
            new FixedListedProjects(),
            new BoardOptions { Owner = "shipped", ProjectNumber = 5 });
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("shipped", 5, Arg.Any<CancellationToken>()).Returns(Healthy());

        var leftOut = await Ask(client, boards);
        var namedAnswer = await Ask(client, boards, "shipped/5", named: true);

        leftOut.Facts.ShouldBeOfType<BoardProgress>().Notes.ShouldBeEmpty();
        namedAnswer.Facts.ShouldBeOfType<BoardProgress>().Notes.ShouldBeEmpty();
        await client.Received(2).GetBoardAsync("shipped", 5, Arg.Any<CancellationToken>());

        var otherClient = Substitute.For<IGitHubBoardClient>();
        var refused = await Ask(otherClient, boards, "acme/1", named: true);

        refused.Refusal.ShouldNotBeNull();
        refused.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        refused.Refusal.Sentence.ShouldContain("shipped/5");
        otherClient.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_NoBoardSetUpAtAll_RefusesAsNoSuchThing()
    {
        var client = Substitute.For<IGitHubBoardClient>();
        var boards = ListedBoardsBuilder.Listing();
        const string sentence = "No board is set up on this computer, so there is nothing to read.";

        var leftOut = await Ask(client, boards);
        var named = await Ask(client, boards, "acme/5", named: true);

        leftOut.Refusal.ShouldNotBeNull();
        leftOut.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        leftOut.Refusal.Sentence.ShouldBe(sentence);
        named.Refusal.ShouldNotBeNull();
        named.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        named.Refusal.Sentence.ShouldBe(sentence);
        client.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_ListedBoardMissingAtTheProvider_RefusesAsNoSuchThingWithoutItsWords()
    {
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ProjectBoardNotFoundException(@"'acme' has no project number 5 at C:\marker\settings"));
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 5));

        var answer = await Ask(client, boards, "acme/5", named: true);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldStartWith("The board 'acme/5' could not be found.");
        answer.Refusal.Sentence.ShouldNotContain("marker", Case.Insensitive);
        answer.Refusal.Sentence.ShouldNotContain("GitHub", Case.Insensitive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_ProviderFails_RefusesAsFailedWithoutTheProvidersWords(bool notFound)
    {
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException(
                @"The GitHub CLI exited with code 4: could not read C:\marker\hosts.yml",
                notFound: notFound));
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 5));

        var answer = await Ask(client, boards, "acme/5", named: true);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.Failed);
        answer.Refusal.Sentence.ShouldStartWith("The board 'acme/5' could not be read.");
        answer.Refusal.Sentence.ShouldNotContain("marker", Case.Insensitive);
        answer.Refusal.Sentence.ShouldNotContain("GitHub", Case.Insensitive);
    }

    [Fact]
    public async Task RunAsync_BoardWithWorkingColumns_GivesCountsAndRowsOnlyForThem()
    {
        var drawn = Board(
            "Roadmap",
            7,
            Column("No Status", Card(1, "Unplaced one"), Card(2, "Unplaced two")),
            Column("Backlog", Card(3, "Backlog one"), Card(4, "Backlog two"), Card(5, "Backlog three")),
            Column("Ready", Card(12, "First", labels: ["bug", "urgent"])),
            Column("In progress", Card(13, "Second"), Card(14, "Third")),
            Column("In review"),
            Column("Done", Card(15, "Done one"), Card(16, "Done two"), Card(17, "Done three"), Card(18, "Done four")));
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>()).Returns(drawn);
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 5));

        var answer = await Ask(client, boards, "acme/5", named: true);

        var facts = answer.Facts.ShouldBeOfType<BoardProgress>();

        facts.Title.ShouldBe("Roadmap");
        facts.Owner.ShouldBe("acme");
        facts.Number.ShouldBe(5);
        facts.ArchivedCount.ShouldBe(7);
        facts.Columns.Select(column => column.Name)
            .ShouldBe(new[] { "No Status", "Backlog", "Ready", "In progress", "In review", "Done" });
        facts.Columns.Select(column => column.Count).ShouldBe(new[] { 2, 3, 1, 2, 0, 4 });
        facts.Columns.Select(column => column.Role).ShouldBe(new ColumnRole?[]
        {
            null, null, ColumnRole.Ready, ColumnRole.InProgress, ColumnRole.InReview, null,
        });

        var first = facts.Columns[2].Cards.ShouldHaveSingleItem();

        first.Number.ShouldBe(12);
        first.Title.ShouldBe("First");
        first.Labels.ShouldBe(new[] { "bug", "urgent" });
        first.Repository.ShouldBe("acme/shop");
        facts.Columns[3].Cards.Select(card => card.Number).ShouldBe(new int?[] { 13, 14 });
        facts.Columns[0].Cards.ShouldBeEmpty();
        facts.Columns[5].Cards.ShouldBeEmpty();
        facts.Notes.ShouldBeEmpty();

        answer.Json().ShouldContain("\"role\":\"InProgress\"");
        answer.Json().ShouldNotContain("ffffff", Case.Insensitive);
    }

    [Fact]
    public async Task RunAsync_ColumnNamesDifferInCaseAndSpaces_ColumnsStillPlayTheirRoles()
    {
        var drawn = Board("Board", 0,
            Column("READY", Card(1, "One")),
            Column("In  Progress", Card(2, "Two")),
            Column("inreview ", Card(3, "Three")));
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>()).Returns(drawn);
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 5));

        var answer = await Ask(client, boards, "acme/5", named: true);

        var facts = answer.Facts.ShouldBeOfType<BoardProgress>();

        facts.Columns.Select(column => column.Role).ShouldBe(new ColumnRole?[]
        {
            ColumnRole.Ready, ColumnRole.InProgress, ColumnRole.InReview,
        });
        facts.Columns.Select(column => column.Cards.Count).ShouldBe(new[] { 1, 1, 1 });
    }

    [Fact]
    public async Task RunAsync_ProjectMapsTheRunMoments_MappedColumnsPlayTheRoles()
    {
        var drawn = Board("Board", 0,
            Column("Ready", Card(1, "One")),
            Column("Doing", Card(2, "Two")),
            Column("Checking", Card(3, "Three")),
            Column("In progress", Card(4, "Four")),
            Column("In review", Card(5, "Five")));
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>()).Returns(drawn);
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry(
            "acme",
            5,
            new StatusMappingOptions { RunStarted = "Doing", PullRequestOpened = "Checking" }));

        var answer = await Ask(client, boards, "acme/5", named: true);

        var facts = answer.Facts.ShouldBeOfType<BoardProgress>();

        facts.Columns.Select(column => column.Role).ShouldBe(new ColumnRole?[]
        {
            ColumnRole.Ready, ColumnRole.InProgress, ColumnRole.InReview, null, null,
        });
        facts.Columns[3].Cards.ShouldBeEmpty();
        facts.Columns[4].Cards.ShouldBeEmpty();
        facts.Notes.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_MappedColumnsBlank_UsesTheUsualNames()
    {
        var drawn = Board("Board", 0,
            Column("In progress", Card(1, "One")),
            Column("In review", Card(2, "Two")));
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>()).Returns(drawn);
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry(
            "acme",
            5,
            new StatusMappingOptions { RunStarted = "   ", PullRequestOpened = null }));

        var answer = await Ask(client, boards, "acme/5", named: true);

        var facts = answer.Facts.ShouldBeOfType<BoardProgress>();

        facts.Columns.Select(column => column.Role).ShouldBe(new ColumnRole?[]
        {
            ColumnRole.InProgress, ColumnRole.InReview,
        });
    }

    [Fact]
    public async Task RunAsync_TwoColumnsMatchOneRole_BothPlayIt()
    {
        var drawn = Board("Board", 0,
            Column("In progress", Card(1, "One")),
            Column("In  Progress", Card(2, "Two")));
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>()).Returns(drawn);
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 5));

        var answer = await Ask(client, boards, "acme/5", named: true);

        var facts = answer.Facts.ShouldBeOfType<BoardProgress>();

        facts.Columns.Select(column => column.Role).ShouldBe(new ColumnRole?[]
        {
            ColumnRole.InProgress, ColumnRole.InProgress,
        });
        facts.Columns.Select(column => column.Cards.Count).ShouldBe(new[] { 1, 1 });
    }

    [Fact]
    public async Task RunAsync_OneColumnMatchesTwoRoles_PlaysTheEarlierAndNotesTheOtherMissing()
    {
        var drawn = Board("Board", 0,
            Column("Ready", Card(1, "One")),
            Column("Doing", Card(2, "Two")));
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>()).Returns(drawn);
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry(
            "acme",
            5,
            new StatusMappingOptions { RunStarted = "Doing", PullRequestOpened = "Doing" }));

        var answer = await Ask(client, boards, "acme/5", named: true);

        var facts = answer.Facts.ShouldBeOfType<BoardProgress>();

        facts.Columns.Select(column => column.Role).ShouldBe(new ColumnRole?[]
        {
            ColumnRole.Ready, ColumnRole.InProgress,
        });
        facts.Notes.ShouldBe(new[] { "No column on this board is the In review column." });
    }

    [Fact]
    public async Task RunAsync_NoColumnNamedReady_NotesNoColumnIsReady()
    {
        var drawn = Board("Board", 0,
            Column("Backlog", Card(1, "One"), Card(2, "Two")),
            Column("In progress", Card(3, "Three")),
            Column("In review"),
            Column("Done", Card(4, "Four"), Card(5, "Five"), Card(6, "Six")));
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>()).Returns(drawn);
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 5));

        var answer = await Ask(client, boards, "acme/5", named: true);

        var facts = answer.Facts.ShouldBeOfType<BoardProgress>();

        facts.Columns.ShouldAllBe(column => column.Role != ColumnRole.Ready);
        facts.Notes.ShouldBe(new[] { "No column on this board is the Ready column." });
        facts.Columns.Select(column => column.Count).ShouldBe(new[] { 2, 1, 0, 3 });
    }

    [Fact]
    public async Task RunAsync_BoardWithNoColumns_GivesNoColumnsAndNotesEveryRoleMissing()
    {
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>())
            .Returns(Board("Empty", 3));
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 5));

        var answer = await Ask(client, boards, "acme/5", named: true);

        var facts = answer.Facts.ShouldBeOfType<BoardProgress>();

        facts.Columns.ShouldBeEmpty();
        facts.ArchivedCount.ShouldBe(3);
        facts.Notes.ShouldBe(new[]
        {
            "No column on this board is the Ready column.",
            "No column on this board is the In progress column.",
            "No column on this board is the In review column.",
        });
    }

    [Fact]
    public async Task RunAsync_CardsWithNoStatus_CountsThemWithoutRows()
    {
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>())
            .Returns(Board("Board", 0, Column("No Status", Card(1, "One"), Card(2, "Two"))));
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 5));

        var answer = await Ask(client, boards, "acme/5", named: true);

        var column = answer.Facts.ShouldBeOfType<BoardProgress>().Columns.ShouldHaveSingleItem();

        column.Count.ShouldBe(2);
        column.Role.ShouldBeNull();
        column.Cards.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_DraftCardInAWorkingColumn_GivesNoNumberOrRepository()
    {
        var drawn = Board("Board", 0,
            Column("Ready", Card(null, "Draft", null), Card(21, "Normal")));
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>()).Returns(drawn);
        var boards = ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 5));

        var answer = await Ask(client, boards, "acme/5", named: true);

        var cards = answer.Facts.ShouldBeOfType<BoardProgress>().Columns.ShouldHaveSingleItem().Cards;

        cards[0].Number.ShouldBeNull();
        cards[0].Title.ShouldBe("Draft");
        cards[0].Repository.ShouldBeNull();
        cards[0].Labels.ShouldBeEmpty();
        cards[1].Number.ShouldBe(21);
        cards[1].Repository.ShouldBe("acme/shop");
    }

    [Fact]
    public async Task RunAsync_ProjectSettingsRefused_NotesItWithoutTheSentence()
    {
        var boards = new ListedBoards(
            new FixedListedProjects(ListedBoardsBuilder.Refusing("acme", 5)),
            new BoardOptions { Owner = "acme", ProjectNumber = 5 });
        var client = Substitute.For<IGitHubBoardClient>();
        client.GetBoardAsync("acme", 5, Arg.Any<CancellationToken>())
            .Returns(Board("Board", 0, Column("Ready", Card(1, "One")), Column("In progress", Card(2, "Two"))));

        var answer = await Ask(client, boards, "acme/5", named: true);

        var facts = answer.Facts.ShouldBeOfType<BoardProgress>();

        await client.Received(1).GetBoardAsync("acme", 5, Arg.Any<CancellationToken>());
        facts.Columns.Select(column => column.Role).ShouldBe(new ColumnRole?[]
        {
            ColumnRole.Ready, ColumnRole.InProgress,
        });
        facts.Notes[0].ShouldBe(
            "This project's settings could not be read, so the In progress and In review columns are found by their usual names only.");

        var json = answer.Json();

        json.ShouldNotContain("GitHub", Case.Insensitive);
        json.ShouldNotContain("gone", Case.Insensitive);
        json.ShouldNotContain("projects", Case.Insensitive);
    }

    [Fact]
    public async Task RunAsync_BoardOfARefusingProject_RefusesAsNotListed()
    {
        var boards = new ListedBoards(
            new FixedListedProjects(ListedBoardsBuilder.Refusing("beta", 7)),
            new BoardOptions { Owner = "acme", ProjectNumber = 5 });
        var client = Substitute.For<IGitHubBoardClient>();

        var answer = await Ask(client, boards, "beta/7", named: true);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("acme/5");
        answer.Refusal.Sentence.ShouldNotContain("gone", Case.Insensitive);
        answer.Refusal.Sentence.ShouldNotContain("GitHub", Case.Insensitive);
        client.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public void Description_Always_NamesNoProviderAndTakesOneOptionalInput()
    {
        var command = new HowIsTheBoardGoing(
            new BoardReader(Substitute.For<IGitHubBoardClient>(), ListedBoardsBuilder.Listing()),
            ListedBoardsBuilder.Listing());

        command.Description.Name.ShouldBe("how_is_the_board_going");
        command.Description.Group.ShouldBe(CommandGroup.Read);
        command.Description.Description.ShouldNotContain("GitHub", Case.Insensitive);

        var input = command.Description.Inputs.ShouldHaveSingleItem();

        input.Name.ShouldBe("board");
        input.Required.ShouldBeFalse();
        input.Description.ShouldNotContain("GitHub", Case.Insensitive);
    }

    private static Task<CommandAnswer> Ask(
        IGitHubBoardClient client,
        ListedBoards boards,
        string? board = null,
        bool named = false)
    {
        var inputs = named
            ? new Dictionary<string, string> { ["board"] = board ?? "" }
            : new Dictionary<string, string>();

        return new CommandCatalogue(
                [new HowIsTheBoardGoing(new BoardReader(client, boards), boards)],
                NullLogger<CommandCatalogue>.Instance,
                new HeldResults())
            .RunAsync("how_is_the_board_going", inputs, Caller, CancellationToken.None);
    }

    // A board, a column and a card have no shared builder: only this command's tests and the
    // controller's own need these shapes, so each class keeps its small helpers.
    private static ProjectBoard Healthy() => Board("Roadmap", 0,
        Column("Ready"),
        Column("In progress"),
        Column("In review"));

    private static ProjectBoard Board(string title, int archived, params BoardColumn[] columns) => new()
    {
        ProjectId = "PVT_board",
        Title = title,
        ArchivedCount = archived,
        Columns = columns,
        FetchedAt = DateTimeOffset.UtcNow,
    };

    private static BoardColumn Column(string name, params BoardCard[] cards) => new()
    {
        Name = name,
        Cards = cards,
    };

    private static BoardCard Card(
        int? number,
        string title,
        string? repository = "acme/shop",
        params string[] labels) => new()
    {
        ItemId = $"PVTI_{title}",
        Number = number,
        Title = title,
        Repository = repository,
        Labels = [.. labels.Select(label => new BoardLabel(label, "ffffff"))],
    };
}
