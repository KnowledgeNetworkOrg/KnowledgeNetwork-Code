using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.LiveUpdates;

/// <summary>
/// Deciding whether a moment in a run should move somebody's card, and to where.
/// </summary>
/// <remarks>
/// Two rules carry everything here. <b>Unmapped means write nothing</b>, so a tool nobody has
/// configured never touches a board it was merely pointed at. And <b>a board that will not take a
/// write must never fail a run</b>: GitHub owns what needs doing, this tool owns the running of it,
/// and a run brought down by a label is the coupling the whole design exists to avoid.
/// </remarks>
public sealed class RunStatusReporterTests
{
    [Fact]
    public async Task ReportAsync_NothingMapped_MovesNothing()
    {
        var writer = new PretendBoardWriter();

        // The shipped default: every moment unmapped. A freshly installed tool pointed at a real
        // board must be able to run without rearranging it.
        await Report(writer, new StatusMappingOptions(), RunMoment.Started);
        await Report(writer, new StatusMappingOptions(), RunMoment.PullRequestOpened);
        await Report(writer, new StatusMappingOptions(), RunMoment.PullRequestMerged);
        await Report(writer, new StatusMappingOptions(), RunMoment.Failed);

        writer.Moves.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReportAsync_PullRequestMergedMapped_MovesToNamedColumn()
    {
        var writer = new PretendBoardWriter();

        // The column a board calls someone's finished work is the board owner's word, never this
        // code's — "Done" here and something else anywhere else.
        var mapping = new StatusMappingOptions { PullRequestMerged = "Done" };

        await Report(writer, mapping, RunMoment.PullRequestMerged);

        writer.Moves.ShouldBe([("PVTI_card", "Done")]);
    }

    [Fact]
    public async Task ReportAsync_PullRequestMergedNotMapped_MovesNothing()
    {
        // The shipped default. Merging closes the linked issue, so a project whose own automation
        // moves the card needs nothing set here, and a tool nobody configured moves nothing.
        var writer = new PretendBoardWriter();

        await Report(writer, new StatusMappingOptions(), RunMoment.PullRequestMerged);

        writer.Moves.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReportAsync_MomentMapped_MovesToNamedColumn()
    {
        var writer = new PretendBoardWriter();

        var mapping = new StatusMappingOptions
        {
            RunStarted = "In progress",
            PullRequestOpened = "In review",
        };

        await Report(writer, mapping, RunMoment.Started);
        await Report(writer, mapping, RunMoment.PullRequestOpened);

        // The column names are the user's, never this code's. "In review" is a column on the board
        // this tool was built against and on nobody else's necessarily.
        writer.Moves.ShouldBe([("PVTI_card", "In progress"), ("PVTI_card", "In review")]);
    }

    [Fact]
    public async Task ReportAsync_FailedNotMapped_MovesNothing()
    {
        var writer = new PretendBoardWriter();
        var mapping = new StatusMappingOptions { RunStarted = "In progress" };

        await Report(writer, mapping, RunMoment.Failed);

        // Moving somebody's card backwards because a machine had a bad minute is worse than leaving
        // it alone, so this moment is unmapped even when the others are set.
        writer.Moves.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReportAsync_NoCardItem_MovesNothing()
    {
        var writer = new PretendBoardWriter();

        await Report(
            writer,
            new StatusMappingOptions { RunStarted = "In progress" },
            RunMoment.Started,
            itemId: null);

        writer.Moves.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReportAsync_BoardRefuses_DoesNotThrow()
    {
        var writer = new PretendBoardWriter(refuse: "GitHub said no.");

        // The work is done, committed and pushed regardless; only the label is missing, and a
        // person can drag that. Throwing here would turn a cosmetic failure into a lost run.
        await Report(writer, new StatusMappingOptions { RunStarted = "In progress" }, RunMoment.Started);

        writer.Moves.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ReportAsync_CardOnSecondListedBoard_MovesToThatBoardsColumnOnThatBoard()
    {
        var writer = new PretendBoardWriter();
        writer.Projects["PVTI_card"] = "PVT_b";
        var boards = ListedBoardsBuilder.Listing(
            ListedBoardsBuilder.Entry("acme", 1, new StatusMappingOptions { RunStarted = "In progress" }),
            ListedBoardsBuilder.Entry("beta", 2, new StatusMappingOptions { RunStarted = "Doing" }));

        await Report(writer, boards, RunMoment.Started, client: Client(("PVT_b", "Beta", 2)));

        // The card is on board B, so it moves by B's mapping, and on B, not on the first board.
        writer.Moves.ShouldBe([("PVTI_card", "Doing")]);
        writer.MoveProjects.ShouldBe(["PVT_b"]);
    }

    [Fact]
    public async Task ReportAsync_CardOnUnlistedBoard_MovesNothingAndLogsOneLine()
    {
        var writer = new PretendBoardWriter();
        writer.Projects["PVTI_card"] = "PVT_c";
        var log = new RecordingLogger<RunStatusReporter>();

        await Report(
            writer,
            ListedBoardsBuilder.Listing(
                ListedBoardsBuilder.Entry("acme", 1, new StatusMappingOptions { RunStarted = "In progress" })),
            RunMoment.Started,
            client: Client(("PVT_c", "gamma", 3)),
            logger: log);

        writer.Moves.ShouldBeEmpty();

        var line = log.Entries.ShouldHaveSingleItem();

        line.Message.ShouldContain("gamma #3", Case.Sensitive);
    }

    [Fact]
    public async Task ReportAsync_GitHubNoLongerHasTheCard_MovesNothing()
    {
        var writer = new PretendBoardWriter();
        writer.Projects["PVTI_card"] = null;

        await Report(writer, new StatusMappingOptions { RunStarted = "In progress" }, RunMoment.Started);

        writer.Moves.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReportAsync_MomentMappedOnlyOnAnotherBoard_MovesNothing()
    {
        // Board A maps the moment, but the card is on B, whose mapping says nothing for it.
        var writer = new PretendBoardWriter();
        writer.Projects["PVTI_card"] = "PVT_b";
        var boards = ListedBoardsBuilder.Listing(
            ListedBoardsBuilder.Entry("acme", 1, new StatusMappingOptions { RunStarted = "In progress" }),
            ListedBoardsBuilder.Entry("beta", 2));

        await Report(writer, boards, RunMoment.Started, client: Client(("PVT_b", "beta", 2)));

        writer.Moves.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReportAsync_MomentNoBoardMaps_AsksGitHubNothing()
    {
        var writer = Substitute.For<IBoardStatusWriter>();
        var client = Substitute.For<IGitHubBoardClient>();
        var boards = ListedBoardsBuilder.Listing(
            ListedBoardsBuilder.Entry("acme", 1, new StatusMappingOptions { RunStarted = "In progress" }),
            ListedBoardsBuilder.Entry("beta", 2));

        await Report(writer, boards, RunMoment.Failed, client: client);

        writer.ShouldHaveReceivedNoCallsBut();
        client.ShouldHaveReceivedNoCallsBut();
    }

    [Fact]
    public async Task ReportAsync_TwoMomentsOnOneBoard_ResolvesItsProjectOnce()
    {
        var writer = new PretendBoardWriter();
        var client = Client();
        var boards = ListedBoardsBuilder.Listing(
            ListedBoardsBuilder.Entry(
                "acme",
                1,
                new StatusMappingOptions { RunStarted = "In progress", PullRequestOpened = "In review" }));
        var reporter = new RunStatusReporter(
            writer,
            new CardBoards(writer, client),
            boards,
            Substitute.For<IRunEventHub>(),
            Claiming(),
            NullLogger<RunStatusReporter>.Instance);
        var run = RunBuilder.Usual().Identified("0badcafe").OnBoardItem("PVTI_card").Build();

        await reporter.ReportAsync(run, RunMoment.Started);
        await reporter.ReportAsync(run, RunMoment.PullRequestOpened);

        writer.Moves.ShouldBe([("PVTI_card", "In progress"), ("PVTI_card", "In review")]);
        await client.Received(1).ResolveProjectAsync(PretendBoardWriter.UsualProject, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(RunMoment.Started)]
    [InlineData(RunMoment.PullRequestOpened)]
    [InlineData(RunMoment.PullRequestMerged)]
    [InlineData(RunMoment.Failed)]
    public async Task ReportAsync_CardOnRefusingBoard_ReturnsTheSentenceAndPublishesTrouble(
        RunMoment moment)
    {
        var refusing = Refusing("acme", 1);
        var boards = new ListedBoards(new FixedListedProjects(refusing), new BoardOptions());
        var writer = new PretendBoardWriter();
        var events = Substitute.For<IRunEventHub>();
        var reporter = new RunStatusReporter(
            writer,
            new CardBoards(writer, Client()),
            boards,
            events,
            Claiming(),
            NullLogger<RunStatusReporter>.Instance);
        var run = RunBuilder.Usual().Identified("0badcafe").OnBoardItem("PVTI_card").Build();
        var position = run.CurrentPosition ?? run.Steps.Count - 1;

        var sentence = await reporter.ReportAsync(run, moment);

        sentence.ShouldBe(refusing.Problem);
        writer.Moves.ShouldBeEmpty();
        events.Received(1).Publish(
            run.Id,
            position,
            run.Steps[position].Name,
            Arg.Is<AgentTrouble>(trouble => trouble.Reason == refusing.Problem));
    }

    [Fact]
    public async Task ReportAsync_TheFeedCannotTakeTheRefusal_StillReturnsTheSentence()
    {
        var refusing = Refusing("acme", 1);
        var boards = new ListedBoards(new FixedListedProjects(refusing), new BoardOptions());
        var writer = new PretendBoardWriter();
        var events = Substitute.For<IRunEventHub>();
        events.When(hub => hub.Publish(
                Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<AgentTrouble>()))
            .Do(_ => throw new InvalidOperationException("The feed is closed."));
        var reporter = new RunStatusReporter(
            writer,
            new CardBoards(writer, Client()),
            boards,
            events,
            Claiming(),
            NullLogger<RunStatusReporter>.Instance);

        var sentence = await reporter.ReportAsync(
            RunBuilder.Usual().Identified("0badcafe").OnBoardItem("PVTI_card").Build(),
            RunMoment.PullRequestMerged);

        sentence.ShouldBe(refusing.Problem);
        writer.Moves.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReportAsync_CardOnAHealthyBoardWhileAnotherRefuses_StillMoves()
    {
        var refusing = Refusing("beta", 2);
        var healthy = ListedBoardsBuilder.Project(
            ListedBoardsBuilder.Entry("acme", 1, new StatusMappingOptions { RunStarted = "In progress" }));
        var boards = new ListedBoards(new FixedListedProjects(refusing, healthy), new BoardOptions());
        var writer = new PretendBoardWriter();
        var reporter = new RunStatusReporter(
            writer,
            new CardBoards(writer, Client()),
            boards,
            Substitute.For<IRunEventHub>(),
            Claiming(),
            NullLogger<RunStatusReporter>.Instance);

        var sentence = await reporter.ReportAsync(
            RunBuilder.Usual().Identified("0badcafe").OnBoardItem("PVTI_card").Build(),
            RunMoment.Started);

        sentence.ShouldBeNull();
        writer.Moves.ShouldBe([("PVTI_card", "In progress")]);
    }

    [Fact]
    public async Task ReportAsync_Started_CallsTheClaimOnceForTheRunsCard()
    {
        var claim = Substitute.For<ICardClaim>();

        await Report(
            new PretendBoardWriter(),
            new StatusMappingOptions { RunStarted = "In progress" },
            RunMoment.Started,
            claim: claim);

        await claim.Received(1).ClaimAsync(
            "someone/some-repo", 36, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(RunMoment.PullRequestOpened)]
    [InlineData(RunMoment.PullRequestMerged)]
    [InlineData(RunMoment.Failed)]
    public async Task ReportAsync_AnotherMoment_NeverClaims(RunMoment moment)
    {
        var claim = Substitute.For<ICardClaim>();
        var mapping = new StatusMappingOptions
        {
            RunStarted = "In progress",
            PullRequestOpened = "In review",
            PullRequestMerged = "Done",
            RunFailed = "Failed",
        };

        await Report(new PretendBoardWriter(), mapping, moment, claim: claim);

        await claim.DidNotReceive().ClaimAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReportAsync_StartedWithNoColumnMapped_StillClaimsAndMovesNothing()
    {
        var writer = new PretendBoardWriter();
        var claim = Substitute.For<ICardClaim>();

        await Report(writer, new StatusMappingOptions(), RunMoment.Started, claim: claim);

        await claim.Received(1).ClaimAsync(
            "someone/some-repo", 36, Arg.Any<CancellationToken>());
        writer.Moves.ShouldBeEmpty();
    }

    [Fact]
    public async Task ReportAsync_ClaimReturnsASentence_PublishesTroubleAndStillMoves()
    {
        const string sentence =
            "GitHub did not add alice as an assignee of acme/widgets #12; "
            + "you may not be allowed to be assigned in that repository. The run goes on.";
        var writer = new PretendBoardWriter();
        var events = Substitute.For<IRunEventHub>();
        var claim = Substitute.For<ICardClaim>();
        claim.ClaimAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(sentence);
        var reporter = new RunStatusReporter(
            writer,
            new CardBoards(writer, Client()),
            ListedBoardsBuilder.Listing(
                ListedBoardsBuilder.Entry(
                    "acme", 1, new StatusMappingOptions { RunStarted = "In progress" })),
            events,
            claim,
            NullLogger<RunStatusReporter>.Instance);
        var run = RunBuilder.Usual()
            .Identified("0badcafe")
            .ForCard(36, "Write the card's status back as a run progresses")
            .OnBoardItem("PVTI_card")
            .Build();
        var position = run.CurrentPosition ?? run.Steps.Count - 1;

        var result = await reporter.ReportAsync(run, RunMoment.Started);

        result.ShouldBeNull();
        writer.Moves.ShouldBe([("PVTI_card", "In progress")]);
        events.Received(1).Publish(
            run.Id,
            position,
            run.Steps[position].Name,
            Arg.Is<AgentTrouble>(trouble => trouble.Reason == sentence));
    }

    [Fact]
    public async Task ReportAsync_ClaimThrows_StillMovesAndDoesNotThrow()
    {
        var writer = new PretendBoardWriter();
        var claim = Substitute.For<ICardClaim>();
        claim.ClaimAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string?>(new InvalidOperationException("The claim broke.")));

        var result = await Report(
            writer,
            new StatusMappingOptions { RunStarted = "In progress" },
            RunMoment.Started,
            claim: claim);

        result.ShouldBeNull();
        writer.Moves.ShouldBe([("PVTI_card", "In progress")]);
    }

    [Fact]
    public async Task ReportAsync_StartedWithNoCardNumber_ClaimsNothing()
    {
        var writer = new PretendBoardWriter();
        var claim = Substitute.For<ICardClaim>();
        var reporter = new RunStatusReporter(
            writer,
            new CardBoards(writer, Client()),
            ListedBoardsBuilder.Listing(
                ListedBoardsBuilder.Entry(
                    "acme", 1, new StatusMappingOptions { RunStarted = "In progress" })),
            Substitute.For<IRunEventHub>(),
            claim,
            NullLogger<RunStatusReporter>.Instance);
        var run = RunBuilder.Usual()
            .Identified("0badcafe")
            .OnBoardItem("PVTI_card")
            .Build() with
        {
            CardNumber = null,
        };

        await reporter.ReportAsync(run, RunMoment.Started);

        await claim.DidNotReceive().ClaimAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReportAsync_NoItemId_ClaimsNothing()
    {
        var claim = Substitute.For<ICardClaim>();

        await Report(
            new PretendBoardWriter(),
            new StatusMappingOptions { RunStarted = "In progress" },
            RunMoment.Started,
            itemId: null,
            claim: claim);

        await claim.DidNotReceive().ClaimAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    private static ICardClaim Claiming(string? sentence = null)
    {
        var claim = Substitute.For<ICardClaim>();
        claim.ClaimAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(sentence));

        return claim;
    }

    private static ListedProject Refusing(string owner, int number) => new()
    {
        Path = $@"C:\projects\{owner}-{number}",
        SharedFile = "owner/name at gone: .kncode/settings.json",
        PersonalFile = @"C:\projects\.kncode\settings.local.json",
        Problem = "gone is not a branch of owner/name on GitHub. Pick another branch.",
        MissingBranch = "gone",
        EarlierBoard = new ProjectKey(owner, number),
    };

    private static Task<string?> Report(
        IBoardStatusWriter writer,
        StatusMappingOptions mapping,
        RunMoment moment,
        string? itemId = "PVTI_card",
        ICardClaim? claim = null) =>
        Report(
            writer,
            ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 1, mapping)),
            moment,
            itemId,
            claim: claim);

    private static Task<string?> Report(
        IBoardStatusWriter writer,
        ListedBoards boards,
        RunMoment moment,
        string? itemId = "PVTI_card",
        IGitHubBoardClient? client = null,
        ILogger<RunStatusReporter>? logger = null,
        ICardClaim? claim = null)
    {
        var boardClient = client ?? Client();
        var reporter = new RunStatusReporter(
            writer,
            new CardBoards(writer, boardClient),
            boards,
            Substitute.For<IRunEventHub>(),
            claim ?? Claiming(),
            logger ?? NullLogger<RunStatusReporter>.Instance);

        return reporter.ReportAsync(
            RunBuilder.Usual()
                .Identified("0badcafe")
                .ForCard(36, "Write the card's status back as a run progresses")
                .OnBoardItem(itemId!)
                .Build(),
            moment);
    }

    /// <summary>
    /// A board client that knows where each project is: the writer's usual project is acme's board
    /// number 1, and the others are as named.
    /// </summary>
    private static IGitHubBoardClient Client(params (string Project, string Owner, int Number)[] others)
    {
        var client = Substitute.For<IGitHubBoardClient>();

        client.ResolveProjectAsync(PretendBoardWriter.UsualProject, Arg.Any<CancellationToken>())
            .Returns(new ProjectLocation("acme", 1));

        foreach (var (project, owner, number) in others)
        {
            client.ResolveProjectAsync(project, Arg.Any<CancellationToken>())
                .Returns(new ProjectLocation(owner, number));
        }

        return client;
    }
}
