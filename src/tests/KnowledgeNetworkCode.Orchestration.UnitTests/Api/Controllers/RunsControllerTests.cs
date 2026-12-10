using KnowledgeNetworkCode.Api.Controllers;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Api.Controllers;

/// <summary>What starting and merging answer when a project's picked branch is missing.</summary>
public sealed class RunsControllerTests
{
    private const string Sentence = "gone is not a branch of owner/name on GitHub. Pick another branch.";

    [Fact]
    public async Task Start_CardOnARefusingBoard_AnswersConflictAndStartsNothing()
    {
        var (controller, runs, _) = New(refusing: true);

        var result = await controller.Start(Request("PVTI_card"), CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<ConflictObjectResult>();

        refused.Value!.GetType().GetProperty("error")!.GetValue(refused.Value).ShouldBe(Sentence);
        await runs.DidNotReceive().StartAsync(Arg.Any<StartRunRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_CardOnAHealthyBoard_GoesAhead()
    {
        var (controller, runs, client) = New(refusing: false);

        var result = await controller.Start(Request("PVTI_card"), CancellationToken.None);

        result.Result.ShouldBeOfType<AcceptedAtActionResult>();
        await runs.Received(1).StartAsync(Arg.Any<StartRunRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_CardOnAHealthyBoardWhileAnotherProjectRefuses_GoesAhead()
    {
        var (controller, runs, _) = New(
            refusing: true,
            projects:
            [
                ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1)),
                Refusing("beta", 2),
            ]);

        var result = await controller.Start(Request("PVTI_card"), CancellationToken.None);

        result.Result.ShouldBeOfType<AcceptedAtActionResult>();
        await runs.Received(1).StartAsync(Arg.Any<StartRunRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_NoItemId_GoesAheadWithoutAskingGitHub()
    {
        var (controller, runs, client) = New(refusing: true);

        var result = await controller.Start(Request(null), CancellationToken.None);

        result.Result.ShouldBeOfType<AcceptedAtActionResult>();
        await runs.Received(1).StartAsync(Arg.Any<StartRunRequest>(), Arg.Any<CancellationToken>());
        await client.DidNotReceive()
            .ResolveProjectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_TheBoardLookupFails_StillGoesAhead()
    {
        var (controller, runs, client) = New(refusing: true);
        client.ResolveProjectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<ProjectLocation>(_ => throw new GitHubCliException("GitHub is away."));

        var result = await controller.Start(Request("PVTI_card"), CancellationToken.None);

        result.Result.ShouldBeOfType<AcceptedAtActionResult>();
        await runs.Received(1).StartAsync(Arg.Any<StartRunRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_ItemIdAndNoBoard_TakesTheBoardFromTheCard()
    {
        var (controller, runs, _) = New(refusing: false);

        await controller.Start(Request("PVTI_card"), CancellationToken.None);

        await runs.Received(1).StartAsync(
            Arg.Is<StartRunRequest>(request => request.BoardOwner == "acme" && request.BoardNumber == 1),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("beta", null)]
    [InlineData(null, 2)]
    public async Task Start_ItemIdAndHalfABoard_TakesTheWholeBoardFromTheCard(string? owner, int? number)
    {
        var (controller, runs, client) = New(refusing: false);
        var request = Request("PVTI_card") with { BoardOwner = owner, BoardNumber = number };

        await controller.Start(request, CancellationToken.None);

        await client.Received(1)
            .ResolveProjectAsync(PretendBoardWriter.UsualProject, Arg.Any<CancellationToken>());
        await runs.Received(1).StartAsync(
            Arg.Is<StartRunRequest>(sent => sent.BoardOwner == "acme" && sent.BoardNumber == 1),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_BoardAlreadySent_DoesNotAskGitHubForIt()
    {
        var (controller, runs, client) = New(refusing: false);
        var request = Request("PVTI_card") with { BoardOwner = "acme", BoardNumber = 1 };

        await controller.Start(request, CancellationToken.None);

        await client.DidNotReceive().ResolveProjectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await runs.Received(1).StartAsync(Arg.Any<StartRunRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_ProfileNamed_PassesItToTheCoordinator()
    {
        var (controller, runs, _) = New(refusing: false);

        await controller.Start(Request("PVTI_card") with { Profile = "mine" }, CancellationToken.None);

        await runs.Received(1).StartAsync(
            Arg.Is<StartRunRequest>(request => request.Profile == "mine"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_ProfileReadFails_Answers502WithItsSentence()
    {
        var (controller, runs, _) = New(refusing: false);
        runs.StartAsync(Arg.Any<StartRunRequest>(), Arg.Any<CancellationToken>())
            .Returns<Run>(_ => throw new GitHubCliException(Sentence));

        var result = await controller.Start(Request(null), CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<ObjectResult>();
        refused.StatusCode.ShouldBe(StatusCodes.Status502BadGateway);
        refused.Value!.GetType().GetProperty("error")!.GetValue(refused.Value).ShouldBe(Sentence);
    }

    [Fact]
    public async Task Defaults_CardOnAProfile_AnswersEachSourceAndNoRefusal()
    {
        var (controller, _, _) = New(refusing: false, howARunGoes: ProfileSource());

        var result = await controller.Defaults("owner/name", "acme", 1, null, CancellationToken.None);

        var answer = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunDefaultsAnswer>();
        answer.Refusal.ShouldBeNull();
        answer.Writer!.From.ShouldBe(ValueSource.Profile);
        answer.LevelFrom.ShouldBe(ValueSource.Profile);
        answer.Profile.ShouldBe("team");
        answer.ProfileIsOwn.ShouldBeFalse();
    }

    [Fact]
    public async Task Defaults_ProfileQueryNamesAnOwnProfile_AnswersItIsOwn()
    {
        var source = ProfileSource(own: true);
        var (controller, _, _) = New(refusing: false, howARunGoes: source);

        var result = await controller.Defaults("owner/name", "acme", 1, "mine", CancellationToken.None);

        var answer = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunDefaultsAnswer>();
        answer.Refusal.ShouldBeNull();
        answer.Profile.ShouldBe("mine");
        answer.ProfileIsOwn.ShouldBeTrue();
        answer.Writer!.From.ShouldBe(ValueSource.OwnProfile);
        await source.Received(1).FindAsync(
            "owner/name", "acme", 1, "mine", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Defaults_ProfileQueryNamesAMissingProfile_AnswersTheRefusal()
    {
        const string refusal = "No profile named 'nope' is yours or the team's.";
        var (controller, _, _) = New(refusing: false, howARunGoes: ProfileSource(problem: refusal));

        var result = await controller.Defaults("owner/name", "acme", 1, "nope", CancellationToken.None);

        var answer = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunDefaultsAnswer>();
        answer.Refusal.ShouldBe(refusal);
        answer.ProfileIsOwn.ShouldBeFalse();
        answer.Writer.ShouldBeNull();
    }

    [Fact]
    public async Task Defaults_ARoleThisComputerCannotRun_ServesItWithItsSentenceAndNoRefusal()
    {
        var (controller, _, _) = New(refusing: false, howARunGoes: ProfileSource(writer: "codex"));

        var result = await controller.Defaults("owner/name", "acme", 1, null, CancellationToken.None);

        var answer = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunDefaultsAnswer>();
        answer.Refusal.ShouldBeNull();
        answer.Writer!.Agent.ShouldBe("codex");
        var warning = answer.Warning.ShouldNotBeNull();
        warning.ShouldContain("Agent 'codex' is not available.");
        warning.ShouldContain("(from the profile 'team' in owner/home at abc1234)");
    }

    [Fact]
    public async Task Defaults_AValueThatWouldRefuse_AnswersTheRefusal()
    {
        var (controller, _, _) = New(refusing: false, howARunGoes: ProfileSource(problem: Sentence));

        var result = await controller.Defaults("owner/name", "acme", 1, null, CancellationToken.None);

        var answer = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunDefaultsAnswer>();
        answer.Refusal.ShouldBe(Sentence);
        answer.Writer.ShouldBeNull();
    }

    [Fact]
    public async Task Defaults_GitHubFailure_Answers502WithItsSentence()
    {
        var (controller, _, _) = New(refusing: false, howARunGoes: ProfileSource(problem: Sentence, github: true));

        var result = await controller.Defaults("owner/name", "acme", 1, null, CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<ObjectResult>();
        refused.StatusCode.ShouldBe(StatusCodes.Status502BadGateway);
        refused.Value!.GetType().GetProperty("error")!.GetValue(refused.Value).ShouldBe(Sentence);
    }

    [Fact]
    public async Task Discard_LocalOnly_PassesItOnToTheCoordinator()
    {
        // Dropped on the way, the default would run the full undo on a done card: close its pull request and move it.
        var (controller, runs, _) = New(refusing: false);
        runs.DiscardAsync("0badcafe", Arg.Any<CancellationToken>(), true)
            .Returns(new PersonActionResult { Succeeded = true, Detail = "The run was discarded." });

        var result = await controller.Discard("0badcafe", localOnly: true);

        result.ShouldBeOfType<NoContentResult>();
        await runs.Received(1).DiscardAsync("0badcafe", Arg.Any<CancellationToken>(), true);
    }

    [Fact]
    public async Task Discard_NoOption_UndoesWhatTheRunPublished()
    {
        var (controller, runs, _) = New(refusing: false);
        runs.DiscardAsync("0badcafe", Arg.Any<CancellationToken>(), false)
            .Returns(new PersonActionResult { Succeeded = true, Detail = "The run was discarded." });

        var result = await controller.Discard("0badcafe");

        result.ShouldBeOfType<NoContentResult>();
        await runs.Received(1).DiscardAsync("0badcafe", Arg.Any<CancellationToken>(), false);
    }

    [Fact]
    public async Task Merge_ResultCarriesANotice_AnswersOkWithIt()
    {
        var (controller, runs, _) = New(refusing: false);
        runs.MergeAsync("0badcafe", Arg.Any<CancellationToken>())
            .Returns(new PersonActionResult
            {
                Succeeded = true,
                Detail = "Merged pull request #12 and cleared the run away.",
                Notice = Sentence,
            });

        var result = await controller.Merge("0badcafe");

        var ok = result.ShouldBeOfType<OkObjectResult>();

        ok.Value!.GetType().GetProperty("notice")!.GetValue(ok.Value).ShouldBe(Sentence);
    }

    [Fact]
    public async Task Merge_ResultCarriesNoNotice_AnswersNoContent()
    {
        var (controller, runs, _) = New(refusing: false);
        runs.MergeAsync("0badcafe", Arg.Any<CancellationToken>())
            .Returns(new PersonActionResult
            {
                Succeeded = true,
                Detail = "Merged pull request #12 and cleared the run away.",
            });

        (await controller.Merge("0badcafe")).ShouldBeOfType<NoContentResult>();
    }

    [Fact]
    public void LetGo_Always_StartsThePassWithoutWaitingForIt()
    {
        // The board's poll must not be held by a pass that reads GitHub while a slow one is running.
        var (controller, runs, _) = New(refusing: false);
        runs.LetGoOfMergedAndClosedAsync(Arg.Any<CancellationToken>())
            .Returns(new TaskCompletionSource().Task);

        var result = controller.LetGo();

        result.ShouldBeOfType<NoContentResult>();
        runs.Received(1).LetGoOfMergedAndClosedAsync(
            Arg.Is<CancellationToken>(token => !token.CanBeCanceled));
    }

    private static StartRunRequest Request(string? itemId) => new()
    {
        Repository = "owner/name",
        ItemId = itemId,
    };

    private static ListedProject Refusing(string owner, int number) => new()
    {
        Path = $@"C:\projects\{owner}-{number}",
        SharedFile = "owner/name at gone: .kncode/settings.json",
        PersonalFile = @"C:\projects\.kncode\settings.local.json",
        Problem = Sentence,
        MissingBranch = "gone",
        EarlierBoard = new ProjectKey(owner, number),
    };

    [Fact]
    public void Spend_RunOnThisComputer_AnswersWhatTheStoreSumsForIt()
    {
        var costs = Substitute.For<IStepCosts>();
        var spend = new RunSpend
        {
            Attempts = [new AttemptSpend
            {
                StepId = 3,
                Attempt = 1,
                Outcome = AgentOutcome.Succeeded,
                FinishedAt = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero),
                SizeInDollars = 0.42m,
            }],
            SizeInDollars = 0.42m,
        };

        costs.SpentBy("a3f21b9c").Returns(spend);

        var (controller, runs, _) = New(refusing: false, costs: costs);

        runs.Find("a3f21b9c").Returns(RunBuilder.Usual().Build());

        controller.Spend("a3f21b9c")
            .Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeSameAs(spend);
    }

    [Fact]
    public void Spend_NoSuchRun_AnswersNotFoundAndReadsNoCosts()
    {
        var costs = Substitute.For<IStepCosts>();
        var (controller, _, _) = New(refusing: false, costs: costs);

        var result = controller.Spend("nope");

        var notFound = result.Result.ShouldBeOfType<NotFoundObjectResult>();

        notFound.Value!.GetType().GetProperty("error")!.GetValue(notFound.Value)
            .ShouldBe("There is no run called 'nope'.");
        costs.DidNotReceive().SpentBy(Arg.Any<string>());
    }

    private static (RunsController Controller, IRunCoordinator Runs, IGitHubBoardClient Client) New(
        bool refusing,
        ListedProject[]? projects = null,
        IHowARunGoesSource? howARunGoes = null,
        IStepCosts? costs = null)
    {
        var runs = Substitute.For<IRunCoordinator>();
        runs.StartAsync(Arg.Any<StartRunRequest>(), Arg.Any<CancellationToken>())
            .Returns(RunBuilder.Usual().Build());

        var writer = new PretendBoardWriter();
        var client = Substitute.For<IGitHubBoardClient>();
        client.ResolveProjectAsync(PretendBoardWriter.UsualProject, Arg.Any<CancellationToken>())
            .Returns(new ProjectLocation("acme", 1));

        var listed = projects is { Length: > 0 }
            ? new FixedListedProjects(projects)
            : refusing
                ? new FixedListedProjects(Refusing("acme", 1))
                : new FixedListedProjects(
                    ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1)));

        var boards = new ListedBoards(listed, new BoardOptions());

        var models = Substitute.For<IAgentModels>();
        models.ListAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AgentEntry>>(
        [
            new AgentEntry
            {
                Name = "claude",
                Available = true,
                Models = ["sonnet"],
                DefaultModel = "sonnet",
                Efforts = ["high"],
                DefaultEffort = "high",
            },
            new AgentEntry
            {
                Name = "opencode",
                Available = true,
                Models = ["big-pickle"],
                DefaultModel = "big-pickle",
                Efforts = [],
                DefaultEffort = "",
            },
        ]));

        var controller = new RunsController(
            runs,
            Substitute.For<IRunEventHub>(),
            Substitute.For<IJudgeSessions>(),
            costs ?? Substitute.For<IStepCosts>(),
            Substitute.For<IHostApplicationLifetime>(),
            boards,
            new CardBoards(writer, client),
            howARunGoes ?? Substitute.For<IHowARunGoesSource>(),
            models,
            NullLogger<RunsController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        return (controller, runs, client);
    }

    /// <summary>A start-values source whose profile the panel resolves, or whose read refuses.</summary>
    private static IHowARunGoesSource ProfileSource(
        string? problem = null, bool github = false, string writer = "claude", bool own = false)
    {
        var source = Substitute.For<IHowARunGoesSource>();

        if (problem is null)
        {
            source.FindAsync(
                    Arg.Any<string>(),
                    Arg.Any<string?>(),
                    Arg.Any<int?>(),
                    Arg.Any<string?>(),
                    Arg.Any<CancellationToken>())
                .Returns(new HowARunGoesFound(
                    new FoundProfile(
                        own
                            ? new ProfileUsed { Name = "mine", AskedFor = "mine", IsOwn = true }
                            : new ProfileUsed
                            {
                                Name = "team",
                                Repository = "owner/home",
                                Commit = "abc1234",
                                AskedFor = "team",
                            },
                        new HowARunGoes
                        {
                            Writer = new RolePick { Agent = writer, Model = "sonnet" },
                            Level = ReviewLevels.StrictName,
                        },
                        []),
                    null,
                    null,
                    "C:/one/.kncode/settings.local.json"));
        }
        else if (github)
        {
            source.FindAsync(
                    Arg.Any<string>(),
                    Arg.Any<string?>(),
                    Arg.Any<int?>(),
                    Arg.Any<string?>(),
                    Arg.Any<CancellationToken>())
                .Returns<HowARunGoesFound>(_ => throw new GitHubCliException(problem));
        }
        else
        {
            source.FindAsync(
                    Arg.Any<string>(),
                    Arg.Any<string?>(),
                    Arg.Any<int?>(),
                    Arg.Any<string?>(),
                    Arg.Any<CancellationToken>())
                .Returns<HowARunGoesFound>(_ => throw new ArgumentException(problem));
        }

        return source;
    }
}
