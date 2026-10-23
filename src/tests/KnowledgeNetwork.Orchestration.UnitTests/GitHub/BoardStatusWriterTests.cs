using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.GitHub;

/// <summary>
/// Moving a card on somebody's project board.
/// </summary>
/// <remarks>
/// The subject here is a translation. A person picks a column by the name they can see; GitHub
/// will only move a card if it is handed an identifier nobody has ever looked at. Everything worth
/// testing is about that gap — that the right identifier is sent, that a name the board does not
/// offer sends nothing at all, and that the translation is not paid for once per card.
/// <para>
/// Archiving needs no translation, only the project's id, so its tests check what is sent and that
/// the read is shared.
/// </para>
/// </remarks>
public sealed class BoardStatusWriterTests
{
    private const string Item = "PVTI_lAHOAn99mM4BdoR7zg5tSSE";

    [Fact]
    public async Task MoveAsync_ColumnName_SendsOptionId()
    {
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        (await writer.MoveAsync(Item, "In review")).ShouldBeTrue();

        var sent = gh.Calls.ShouldHaveSingleItem();

        sent.ShouldContain("project=PVT_board");
        sent.ShouldContain($"item={Item}");
        sent.ShouldContain("field=PVTSSF_status");

        // The identifier of the option called "In review" — never the name, which GitHub refuses.
        sent.ShouldContain("option=df73e18b");

        sent.ShouldContain(argument => argument.Contains("updateProjectV2ItemFieldValue"));
        BoardWasRead(boards, times: 1);
    }

    [Fact]
    public async Task MoveAsync_ColumnNameOddlyTyped_StillMatches()
    {
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        (await writer.MoveAsync(Item, "  in REVIEW ")).ShouldBeTrue();
        gh.Calls.ShouldHaveSingleItem().ShouldContain("option=df73e18b");
    }

    [Fact]
    public async Task MoveAsync_UnknownColumn_SendsNothing()
    {
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        // A column that was renamed or never existed. This is a settings mistake, and the settings
        // page already says so; what matters here is that nothing is guessed and nothing is sent.
        (await writer.MoveAsync(Item, "Awaiting Triage")).ShouldBeFalse();
        gh.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task MoveAsync_TwoMoves_ReadsBoardOnce()
    {
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        await writer.MoveAsync(Item, "In progress");
        await writer.MoveAsync(Item, "In review");

        // Which column is which changes about as often as somebody redesigns their board. Paying a
        // whole board read per card would make every run slower for a fact that does not move.
        BoardWasRead(boards, times: 1);
        gh.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task MoveAsync_ColumnNotSeenBefore_ReadsBoardAgain()
    {
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        await writer.MoveAsync(Item, "In review");

        // Somebody adds a column while the tool is running. A remembered answer would make a
        // correct setting silently do nothing, which is the worst way for this to be wrong.
        BoardAnswersWith(boards, Board([
            new BoardStatusOption("47fc9ee4", "In progress"),
            new BoardStatusOption("df73e18b", "In review"),
            new BoardStatusOption("aa11bb22", "Blocked"),
        ]));

        (await writer.MoveAsync(Item, "Blocked")).ShouldBeTrue();
        BoardWasRead(boards, times: 2);
        gh.Calls[^1].ShouldContain("option=aa11bb22");
    }

    [Fact]
    public async Task MoveAsync_NoStatusField_ReturnsFalse()
    {
        // Returns false rather than throwing: a project with no status field is a settings
        // problem, not a reason to stop a run.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        BoardAnswersWith(boards, new ProjectBoard
        {
            ProjectId = "PVT_board",
            Title = "A project with no columns",
            Columns = [],
            FetchedAt = DateTimeOffset.UtcNow,
        });

        (await writer.MoveAsync(Item, "In review")).ShouldBeFalse();
        gh.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task MoveAsync_GateHeldPastTheLimit_ThrowsWithASentence()
    {
        // A board read that never returns holds the gate. A second move must be told the board is
        // busy, never that the column is gone, which is what false would mean.
        var gh = new RecordingGh();
        var boards = Substitute.For<IGitHubBoardClient>();
        var reading = new TaskCompletionSource();
        var never = new TaskCompletionSource<ProjectBoard>();

        boards.GetBoardAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                reading.TrySetResult();

                return never.Task;
            });

        var writer = new BoardStatusWriter(
            gh,
            boards,
            ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("someone", 2)),
            NullLogger<BoardStatusWriter>.Instance,
            gateWait: TimeSpan.FromMilliseconds(50));

        var holding = writer.MoveAsync(Item, "In review");

        await reading.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The ceiling makes a lost limit fail the test rather than hang the suite.
        var caught = await Should.ThrowAsync<GitHubCliException>(
            () => writer.MoveAsync(Item, "In progress").WaitAsync(TimeSpan.FromSeconds(10)));

        caught.Message.ShouldBe(
            "The board was busy for more than 2 minutes, so the card was not moved. Try again.");

        never.SetResult(Board([new BoardStatusOption("df73e18b", "In review")]));

        (await holding.WaitAsync(TimeSpan.FromSeconds(10))).ShouldBeTrue();
    }

    [Fact]
    public async Task ArchiveAsync_Card_SendsProjectAndItemIds()
    {
        // Archiving is a change to somebody's board, so what it sends has to be exactly right:
        // the project and the item, and nothing about a column.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        (await writer.ArchiveAsync(Item)).ShouldBeTrue();

        var sent = gh.Calls.ShouldHaveSingleItem();

        sent.ShouldContain("project=PVT_board");
        sent.ShouldContain($"item={Item}");
        sent.ShouldContain(argument => argument.Contains("archiveProjectV2Item"));
        sent.ShouldNotContain(argument => argument.StartsWith("field=")
            || argument.StartsWith("option="));
        BoardWasRead(boards, times: 1);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ArchiveAsync_BlankItemId_SendsNothing(string itemId)
    {
        // A blank id names no card, so there is nothing to archive and nothing to send.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        (await writer.ArchiveAsync(itemId)).ShouldBeFalse();
        gh.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task ArchiveAsync_NoStatusField_SendsNothing()
    {
        // A project with no Status field is a settings problem this tool cannot draw at all, so
        // archiving refuses it rather than reading a board it could never show.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        BoardAnswersWith(boards, new ProjectBoard
        {
            ProjectId = "PVT_board",
            Title = "A project with no columns",
            Columns = [],
            FetchedAt = DateTimeOffset.UtcNow,
        });

        (await writer.ArchiveAsync(Item)).ShouldBeFalse();
        gh.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task ArchiveAsync_CardGone_ThrowsCardNotFound()
    {
        // Archiving a card deleted on GitHub is a 404 saying so, not GitHub's failure.
        var writer = Writer(new AnsweringGh(_ => throw NotFound(Item)), out _);

        var caught = await Should.ThrowAsync<BoardCardNotFoundException>(() => writer.ArchiveAsync(Item));
        caught.ShouldBeOfType<BoardCardNotFoundException>();

        caught.ItemId.ShouldBe(Item);
        caught.IsAfterCard.ShouldBeFalse();
    }

    [Fact]
    public async Task ArchiveAsync_AfterMove_ReadsBoardOnce()
    {
        // Archiving needs the project id, which moving's own board read already resolved, so the
        // two share one read rather than paying for another.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        await writer.MoveAsync(Item, "In review");

        (await writer.ArchiveAsync(Item)).ShouldBeTrue();
        gh.Calls.Count.ShouldBe(2);
        BoardWasRead(boards, times: 1);
    }

    [Fact]
    public async Task MoveAsync_AfterItem_SendsPositionAfterIt()
    {
        // A drag inside a column is a reorder, and GitHub keeps that order on the project item.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        (await writer.MoveAsync(Item, "In review", "PVTI_prev")).ShouldBeTrue();

        gh.Calls.Count.ShouldBe(2);

        var placed = gh.Calls[0];

        placed.ShouldContain("project=PVT_board");
        placed.ShouldContain($"item={Item}");
        placed.ShouldContain("after=PVTI_prev");
        placed.ShouldContain(argument => argument.Contains("updateProjectV2ItemPosition"));
    }

    [Fact]
    public async Task MoveAsync_NoAfter_SendsPositionAtTop()
    {
        // Dropping a card first in its column is as ordinary as dropping it after another.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        (await writer.MoveAsync(Item, "In review", (string?)null)).ShouldBeTrue();

        gh.Calls.Count.ShouldBe(2);

        var placed = gh.Calls[0];

        placed.ShouldNotContain(argument => argument.StartsWith("after="));
        placed.ShouldContain(argument => argument.Contains("updateProjectV2ItemPosition"));
    }

    [Fact]
    public async Task MoveAsync_NewColumn_WritesPositionBeforeStatus()
    {
        // A failure between the two then leaves the card in its column, so "not moved" is true.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        (await writer.MoveAsync(Item, "In review", "PVTI_prev")).ShouldBeTrue();

        gh.Calls.Count.ShouldBe(2);
        gh.Calls[0].ShouldContain(argument => argument.Contains("updateProjectV2ItemPosition"));
        gh.Calls[1].ShouldContain(argument => argument.Contains("updateProjectV2ItemFieldValue"));
    }

    [Fact]
    public async Task MoveAsync_PositionFails_ThrowsWithoutWritingStatus()
    {
        // The 502 the person sees says the card did not move, which is only true if it did not.
        var gh = new AnsweringGh(args => args.Any(argument => argument.Contains("updateProjectV2ItemPosition"))
            ? throw new GitHubCliException("Could not resolve to a node with the global id of 'PVTI_prev'")
            : "{}");
        var writer = Writer(gh, out _);

        var caught = await Should.ThrowAsync<GitHubCliException>(
            () => writer.MoveAsync(Item, "In review", "PVTI_prev"));
        caught.ShouldBeOfType<GitHubCliException>();

        caught.Message.ShouldContain("PVTI_prev", Case.Sensitive);
        gh.Calls.ShouldNotContain(call => call.Any(argument => argument.Contains("updateProjectV2ItemFieldValue")));
    }

    [Fact]
    public async Task MoveAsync_CardGone_ThrowsCardNotFound()
    {
        // A card deleted on GitHub since the board was drawn is a 404 the person can act on, not a 502.
        var gh = PositionNotFound(Item);
        var writer = Writer(gh, out _);

        var caught = await Should.ThrowAsync<BoardCardNotFoundException>(
            () => writer.MoveAsync(Item, "In review", "PVTI_prev"));
        caught.ShouldBeOfType<BoardCardNotFoundException>();

        caught.ItemId.ShouldBe(Item);
        caught.IsAfterCard.ShouldBeFalse();
        gh.Calls.ShouldNotContain(call => call.Any(argument => argument.Contains("updateProjectV2ItemFieldValue")));
    }

    [Fact]
    public async Task MoveAsync_AfterCardGone_ThrowsAfterCardNotFound()
    {
        // The moved card is still there, so the person is told it was the one it was dropped after.
        var gh = PositionNotFound("PVTI_prev");
        var writer = Writer(gh, out _);

        var caught = await Should.ThrowAsync<BoardCardNotFoundException>(
            () => writer.MoveAsync(Item, "In review", "PVTI_prev"));
        caught.ShouldBeOfType<BoardCardNotFoundException>();

        caught.ItemId.ShouldBe("PVTI_prev");
        caught.IsAfterCard.ShouldBeTrue();
        gh.Calls.ShouldNotContain(call => call.Any(argument => argument.Contains("updateProjectV2ItemFieldValue")));
    }

    [Fact]
    public async Task MoveAsync_NotFoundNamesNoCard_ThrowsGitHubsSentence()
    {
        // The mutation names the project too, and a missing project is not a missing card.
        var writer = Writer(PositionNotFound("PVT_board"), out _);

        var caught = await Should.ThrowAsync<GitHubCliException>(
            () => writer.MoveAsync(Item, "In review", "PVTI_prev"));
        caught.ShouldBeOfType<GitHubCliException>();

        caught.Message.ShouldContain("PVT_board", Case.Sensitive);
    }

    [Fact]
    public async Task MoveAsync_NullStatus_WritesOnlyPosition()
    {
        // A reorder keeps its column, which may be one the Status field no longer offers.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        (await writer.MoveAsync(Item, null, "PVTI_prev")).ShouldBeTrue();

        var placed = gh.Calls.ShouldHaveSingleItem();

        placed.ShouldContain(argument => argument.Contains("updateProjectV2ItemPosition"));
    }

    [Fact]
    public async Task MoveAsync_NoStatusColumn_ClearsStatus()
    {
        // No Status is drawn by this tool and offered by no option, so it is reached by clearing.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        (await writer.MoveAsync(Item, ProjectBoard.NoStatusColumnName, null)).ShouldBeTrue();

        gh.Calls.Count.ShouldBe(2);

        var cleared = gh.Calls[1];

        cleared.ShouldContain(argument => argument.Contains("clearProjectV2ItemFieldValue"));
        cleared.ShouldContain("field=PVTSSF_status");
        cleared.ShouldNotContain(argument => argument.StartsWith("option="));
        BoardWasRead(boards, times: 1);
    }

    [Fact]
    public async Task MoveAsync_NoStatusColumnOddlyTyped_ClearsStatus()
    {
        // The column is matched as every other column is, so its name's case and spaces don't count.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        (await writer.MoveAsync(Item, "  no STATUS ", null)).ShouldBeTrue();

        gh.Calls[^1].ShouldContain(argument => argument.Contains("clearProjectV2ItemFieldValue"));
    }

    [Fact]
    public async Task MoveAsync_NoStatusColumnNoStatusField_SendsNothing()
    {
        // With no Status field there is nothing to clear, and a place alone would be half a move.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        BoardAnswersWith(boards, new ProjectBoard
        {
            ProjectId = "PVT_board",
            Title = "A project with no columns",
            Columns = [],
            FetchedAt = DateTimeOffset.UtcNow,
        });

        (await writer.MoveAsync(Item, ProjectBoard.NoStatusColumnName, null)).ShouldBeFalse();
        gh.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task MoveAsync_RealNoStatusOption_SetsIt()
    {
        // A person may name a real option "No Status"; a drop there sets it rather than clearing.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        BoardAnswersWith(boards, Board([
            new BoardStatusOption("f75ad846", "Backlog"),
            new BoardStatusOption("0b5e7a11", "no status"),
        ]));

        (await writer.MoveAsync(Item, ProjectBoard.NoStatusColumnName, null)).ShouldBeTrue();

        gh.Calls[^1].ShouldContain("option=0b5e7a11");
        gh.Calls.ShouldNotContain(call => call.Any(argument => argument.Contains("clearProjectV2ItemFieldValue")));
    }

    [Fact]
    public async Task MoveAsync_RealNoStatusRenamedSince_ClearsStatus()
    {
        // Once the real option is renamed, No Status names the column of unset cards again, and a
        // drop there must clear rather than set the renamed option from the last read.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        BoardAnswersWith(boards, Board([
            new BoardStatusOption("f75ad846", "Backlog"),
            new BoardStatusOption("0b5e7a11", "No Status"),
        ]));
        await writer.MoveAsync(Item, "Backlog", null);

        BoardAnswersWith(boards, Board([
            new BoardStatusOption("f75ad846", "Backlog"),
            new BoardStatusOption("0b5e7a11", "Waiting"),
        ]));

        (await writer.MoveAsync(Item, ProjectBoard.NoStatusColumnName, null)).ShouldBeTrue();

        gh.Calls[^1].ShouldContain(argument => argument.Contains("clearProjectV2ItemFieldValue"));
        gh.Calls[^1].ShouldNotContain("option=0b5e7a11");
        BoardWasRead(boards, times: 2);
    }

    [Fact]
    public async Task MoveAsync_RealNoStatusAddedSince_ClearsStatus()
    {
        // Once a real No Status option is added, the board names its column of unset cards apart.
        // The last read does not know that name yet, and the first drop there must still clear.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        BoardAnswersWith(boards, Board([new BoardStatusOption("f75ad846", "Backlog")]));
        await writer.MoveAsync(Item, "Backlog", null);

        var added = Board([
            new BoardStatusOption("f75ad846", "Backlog"),
            new BoardStatusOption("0b5e7a11", "No Status"),
        ]);
        BoardAnswersWith(boards, added);

        (await writer.MoveAsync(Item, added.UnsetColumnName, null)).ShouldBeTrue();

        gh.Calls[^1].ShouldContain(argument => argument.Contains("clearProjectV2ItemFieldValue"));
        gh.Calls[^1].ShouldNotContain("option=0b5e7a11");
        BoardWasRead(boards, times: 2);
    }

    [Fact]
    public async Task MoveAsync_ColumnRenamedAndNameReused_SetsTheNewOption()
    {
        // "In review" renamed "QA" and a new "In review" added: the drop goes where the board now
        // draws that name, not to the option the last read had under it.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        await writer.MoveAsync(Item, "In review", null);

        BoardAnswersWith(boards, Board([
            new BoardStatusOption("df73e18b", "QA"),
            new BoardStatusOption("c0ffee00", "In review"),
        ]));

        (await writer.MoveAsync(Item, "In review", null)).ShouldBeTrue();

        gh.Calls[^1].ShouldContain("option=c0ffee00");
    }

    [Fact]
    public async Task MoveAsync_UnsetColumnBesideRealNoStatus_ClearsStatus()
    {
        // Beside a real "No Status" option the board names its column of unset cards apart, and a
        // drop there still clears, as a drop into the board's usual No Status does.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        var board = Board([
            new BoardStatusOption("f75ad846", "Backlog"),
            new BoardStatusOption("0b5e7a11", "no status"),
        ]);
        BoardAnswersWith(boards, board);

        (await writer.MoveAsync(Item, board.UnsetColumnName, null)).ShouldBeTrue();

        gh.Calls[^1].ShouldContain(argument => argument.Contains("clearProjectV2ItemFieldValue"));
        gh.Calls.ShouldNotContain(call => call.Any(argument => argument.StartsWith("option=")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task MoveAsync_BlankStatus_SendsNothing(string status)
    {
        // A blank column names none, and is not a way of saying "stay put", which is null.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        (await writer.MoveAsync(Item, status, "PVTI_prev")).ShouldBeFalse();
        gh.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task MoveAsync_NewColumn_WritesBothToOneProject()
    {
        // Half a move on one project and half on another would be worse than either.
        var gh = new RecordingGh();
        var writer = Writer(gh, out var boards);

        (await writer.MoveAsync(Item, "In review", "PVTI_prev")).ShouldBeTrue();

        gh.Calls.ShouldAllBe(call => call.Contains("project=PVT_board"));
        BoardWasRead(boards, times: 1);
    }

    [Fact]
    public async Task MoveAsync_ProjectId_ReadsThatProjectAndWritesThere()
    {
        // A shown board may be another project than the first listed one; its item ids are only on it.
        var gh = new RecordingGh();
        var boards = Substitute.For<IGitHubBoardClient>();
        boards.GetBoardAsync("PVT_other", Arg.Any<CancellationToken>())
            .Returns(Board([new BoardStatusOption("df73e18b", "In review")]) with { ProjectId = "PVT_other" });
        var writer = new BoardStatusWriter(
            gh,
            boards,
            ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("someone", 2)),
            NullLogger<BoardStatusWriter>.Instance);

        (await writer.MoveAsync(Item, "In review", projectId: "PVT_other")).ShouldBeTrue();

        gh.Calls.ShouldHaveSingleItem().ShouldContain("project=PVT_other");
        await boards.Received(1).GetBoardAsync("PVT_other", Arg.Any<CancellationToken>());
        await boards.DidNotReceive().GetBoardAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MoveAsync_BoardsAlternate_ReadsEachBoardOnce()
    {
        // Two boards' runs move cards side by side; a cache of one board would re-read on every move.
        var gh = new RecordingGh();
        var boards = Substitute.For<IGitHubBoardClient>();
        BoardAnswersWith(boards, Board([new BoardStatusOption("df73e18b", "In review")]));
        boards.GetBoardAsync("PVT_other", Arg.Any<CancellationToken>())
            .Returns(Board([new BoardStatusOption("0b7e2c41", "In review")]) with { ProjectId = "PVT_other" });
        var writer = new BoardStatusWriter(
            gh,
            boards,
            ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("someone", 2)),
            NullLogger<BoardStatusWriter>.Instance);

        await writer.MoveAsync(Item, "In review");
        await writer.MoveAsync(Item, "In review", projectId: "PVT_other");
        await writer.MoveAsync(Item, "In review");

        BoardWasRead(boards, times: 1);
        await boards.Received(1).GetBoardAsync("PVT_other", Arg.Any<CancellationToken>());
        gh.Calls[0].ShouldContain("project=PVT_board");
        gh.Calls[0].ShouldContain("option=df73e18b");
        gh.Calls[1].ShouldContain("project=PVT_other");
        gh.Calls[1].ShouldContain("option=0b7e2c41");
        gh.Calls[2].ShouldContain("project=PVT_board");
    }

    [Fact]
    public async Task ProjectOfAsync_SameCardTwice_AsksGitHubOnce()
    {
        // A card never changes project, so what GitHub said is kept.
        var gh = new AnsweringGh(_ => ItemAnswer("PVT_other", AnIssue));
        var writer = Writer(gh, out _);

        (await writer.ProjectOfAsync(Item)).ShouldBe("PVT_other");
        (await writer.ProjectOfAsync(Item)).ShouldBe("PVT_other");

        gh.Calls.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ProjectOfAsync_GitHubHasNoSuchCard_ReturnsNullAndKeepsNothing()
    {
        // A card may come back, such as one restored from the archive, so a no is not remembered.
        var gh = new AnsweringGh(_ => throw NotFound(Item));
        var writer = Writer(gh, out _);

        (await writer.ProjectOfAsync(Item)).ShouldBeNull();
        (await writer.ProjectOfAsync(Item)).ShouldBeNull();

        gh.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task ProjectOfAsync_NodeIsNotAProjectItem_ReturnsNull()
    {
        var gh = new AnsweringGh(_ => """{ "data": { "node": {} } }""");
        var writer = Writer(gh, out _);

        (await writer.ProjectOfAsync(Item)).ShouldBeNull();
    }

    [Fact]
    public async Task ProjectOfAsync_GitHubCannotBeReached_Throws()
    {
        var writer = Writer(new RefusingGh("Could not reach GitHub"), out _);

        var caught = await Should.ThrowAsync<GitHubCliException>(() => writer.ProjectOfAsync(Item));

        caught.Message.ShouldContain("Could not reach GitHub", Case.Sensitive);
    }

    [Fact]
    public async Task CloseIssueAsync_ProjectId_ClosesOnThatProject()
    {
        var gh = new AnsweringGh(_ => ItemAnswer("PVT_other", AnIssue));
        var boards = Substitute.For<IGitHubBoardClient>();
        boards.GetBoardAsync("PVT_other", Arg.Any<CancellationToken>())
            .Returns(Board([new BoardStatusOption("df73e18b", "In review")]) with { ProjectId = "PVT_other" });
        var writer = new BoardStatusWriter(
            gh,
            boards,
            ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("someone", 2)),
            NullLogger<BoardStatusWriter>.Instance);

        (await writer.CloseIssueAsync(Item, projectId: "PVT_other")).ShouldBeTrue();

        gh.Calls[^1].ShouldBe(["issue", "close", "218", "--repo", "someone/repo", "--reason", "completed"]);
    }

    [Fact]
    public async Task MoveAsync_UnknownColumn_SendsNoPosition()
    {
        // A card placed but not moved would sit at a spot in its old column nobody chose.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        (await writer.MoveAsync(Item, "Awaiting Triage", "PVTI_prev")).ShouldBeFalse();
        gh.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task CloseIssueAsync_IssueOnThisBoard_SendsCloseCompleted()
    {
        // Done closes the issue, and GitHub records why it closed.
        var gh = new AnsweringGh(_ => ItemAnswer("PVT_board", AnIssue));
        var writer = Writer(gh, out _);

        (await writer.CloseIssueAsync(Item)).ShouldBeTrue();

        gh.Calls[0].ShouldContain($"item={Item}");
        gh.Calls[^1].ShouldBe(["issue", "close", "218", "--repo", "someone/repo", "--reason", "completed"]);
    }

    [Fact]
    public async Task ReopenIssueAsync_IssueOnThisBoard_SendsReopen()
    {
        // Taking a card out of Done reopens the issue it closed.
        var gh = new AnsweringGh(_ => ItemAnswer("PVT_board", AnIssue));
        var writer = Writer(gh, out _);

        (await writer.ReopenIssueAsync(Item)).ShouldBeTrue();

        gh.Calls[0].ShouldContain($"item={Item}");
        gh.Calls[^1].ShouldBe(["issue", "reopen", "218", "--repo", "someone/repo"]);
    }

    [Theory]
    [MemberData(nameof(NotAnIssueOnThisBoard))]
    public async Task CloseIssueAsync_NotAnIssueOnThisBoard_SendsNoCommand(string answer)
    {
        // Any page can POST an item id here, so it may close only what this board shows as an issue.
        var gh = new AnsweringGh(_ => answer);
        var writer = Writer(gh, out _);

        (await writer.CloseIssueAsync(Item)).ShouldBeFalse();
        gh.Calls.ShouldNotContain(call => call[0] == "issue");
    }

    [Theory]
    [MemberData(nameof(NotAnIssueOnThisBoard))]
    public async Task ReopenIssueAsync_NotAnIssueOnThisBoard_SendsNoCommand(string answer)
    {
        // Any page can POST an item id here, so it may reopen only what this board shows as an issue.
        var gh = new AnsweringGh(_ => answer);
        var writer = Writer(gh, out _);

        (await writer.ReopenIssueAsync(Item)).ShouldBeFalse();
        gh.Calls.ShouldNotContain(call => call[0] == "issue");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CloseIssueAsync_BlankItemId_SendsNothing(string itemId)
    {
        // A blank id names no card, so there is nothing to look up and nothing to close.
        var gh = new RecordingGh();
        var writer = Writer(gh, out _);

        (await writer.CloseIssueAsync(itemId)).ShouldBeFalse();
        gh.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task CloseIssueAsync_UnknownItem_ThrowsCardNotFound()
    {
        // A deleted or made-up item id names no card, so the person is told that, not that GitHub failed.
        var gh = new AnsweringGh(_ => throw NotFound(Item));
        var writer = Writer(gh, out _);

        var caught = await Should.ThrowAsync<BoardCardNotFoundException>(() => writer.CloseIssueAsync(Item));
        caught.ShouldBeOfType<BoardCardNotFoundException>();
        caught.ItemId.ShouldBe(Item);
        gh.Calls.ShouldNotContain(call => call[0] == "issue");
    }

    [Fact]
    public async Task ReopenIssueAsync_UnknownItem_ThrowsCardNotFound()
    {
        // The reopen is offered from the popup, where the card may since have been deleted.
        var gh = new AnsweringGh(_ => throw NotFound(Item));
        var writer = Writer(gh, out _);

        (await Should.ThrowAsync<BoardCardNotFoundException>(() => writer.ReopenIssueAsync(Item)))
            .ShouldBeOfType<BoardCardNotFoundException>();
        gh.Calls.ShouldNotContain(call => call[0] == "issue");
    }

    [Fact]
    public async Task CloseIssueAsync_GitHubRefuses_ThrowsItsSentence()
    {
        // A refusal is an ordinary error carrying GitHub's sentence, so the caller can show it.
        var writer = Writer(new RefusingGh("Resource not accessible by integration"), out _);

        var caught = await Should.ThrowAsync<GitHubCliException>(() => writer.CloseIssueAsync(Item));
        caught.ShouldBeOfType<GitHubCliException>();

        caught.Message.ShouldContain("Resource not accessible by integration", Case.Sensitive);
    }

    [Fact]
    public async Task ReopenIssueAsync_GitHubRefuses_ThrowsItsSentence()
    {
        // The reopen is offered from the popup, and its refusal has to reach the same notice.
        var writer = Writer(new RefusingGh("Could not resolve to an issue"), out _);

        var caught = await Should.ThrowAsync<GitHubCliException>(() => writer.ReopenIssueAsync(Item));
        caught.ShouldBeOfType<GitHubCliException>();

        caught.Message.ShouldContain("Could not resolve to an issue", Case.Sensitive);
    }

    private const string AnIssue = """
        { "__typename": "Issue", "number": 218, "repository": { "nameWithOwner": "someone/repo" } }
        """;

    /// <summary>
    /// A pull request, a draft, an issue on another project, and the id of something that is not a
    /// project item, which the item query's fragment answers with an empty node.
    /// </summary>
    public static TheoryData<string> NotAnIssueOnThisBoard =>
    [
        ItemAnswer("PVT_board", """{ "__typename": "PullRequest" }"""),
        ItemAnswer("PVT_board", """{ "__typename": "DraftIssue" }"""),
        ItemAnswer("PVT_elsewhere", AnIssue),
        """{ "data": { "node": {} } }""",
    ];

    /// <summary>What the runner raises when gh reports a GraphQL NOT_FOUND for <paramref name="id"/>.</summary>
    private static GitHubCliException NotFound(string id) => new(
        $"The GitHub CLI exited with code 1: gh: Could not resolve to a node with the global id of '{id}'",
        notFound: true,
        notFoundIds: [id]);

    /// <summary>A GitHub CLI whose position mutation finds no node <paramref name="id"/>.</summary>
    private static AnsweringGh PositionNotFound(string id) =>
        new(args => args.Any(argument => argument.Contains("updateProjectV2ItemPosition"))
            ? throw NotFound(id)
            : "{}");

    /// <summary>GitHub's answer to the writer's item query, for an item on <paramref name="project"/>.</summary>
    private static string ItemAnswer(string project, string content) =>
        $$"""{ "data": { "node": { "project": { "id": "{{project}}" }, "content": {{content}} } } }""";

    /// <summary>A GitHub CLI that records each call and answers it as the test says.</summary>
    private sealed class AnsweringGh(Func<IReadOnlyList<string>, string> answer) : IGhCliRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<string> RunAsync(
            IReadOnlyList<string> args,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(args);

            return Task.FromResult(answer(args));
        }
    }

    private static IBoardStatusWriter Writer(IGhCliRunner gh, out IGitHubBoardClient boards)
    {
        boards = Substitute.For<IGitHubBoardClient>();

        BoardAnswersWith(boards, Board([
            new BoardStatusOption("f75ad846", "Backlog"),
            new BoardStatusOption("47fc9ee4", "In progress"),
            new BoardStatusOption("df73e18b", "In review"),
        ]));

        return new BoardStatusWriter(
            gh,
            boards,
            ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("someone", 2)),
            NullLogger<BoardStatusWriter>.Instance);
    }

    /// <summary>Sets the board the stand-in answers with: the starting board, or a later change to it.</summary>
    private static void BoardAnswersWith(IGitHubBoardClient boards, ProjectBoard board) =>
        boards.GetBoardAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(board);

    /// <summary>Checks the board was read exactly this many times; setting its answer does not count.</summary>
    private static void BoardWasRead(IGitHubBoardClient boards, int times) =>
        boards.Received(times).GetBoardAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());

    private static ProjectBoard Board(IReadOnlyList<BoardStatusOption> options) => new()
    {
        ProjectId = "PVT_board",
        Title = "A project",
        Columns = [],
        FetchedAt = DateTimeOffset.UtcNow,
        StatusFieldId = "PVTSSF_status",
        StatusChoices = options,
    };
}
