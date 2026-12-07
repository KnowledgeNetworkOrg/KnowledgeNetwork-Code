using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncProfileTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_ATeamProfile_StoresTheProfileAndEachSource()
    {
        var found = new HowARunGoesFound(
            new FoundProfile(
                new ProfileUsed
                {
                    Name = "team",
                    Repository = "acme/shop",
                    Commit = "abc1234",
                    AskedFor = "team",
                },
                new HowARunGoes
                {
                    Writer = new RolePick { Agent = "claude" },
                    Level = ReviewLevels.StrictName,
                },
                []),
            null,
            null,
            "C:/one/.kncode/settings.local.json");

        var source = Substitute.For<IHowARunGoesSource>();
        source.FindAsync(
                Arg.Any<string>(),
                Arg.Any<string?>(),
                Arg.Any<int?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(found);

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request(level: ""),
            howARunGoes: source);

        run.Picks!.Profile.ShouldNotBeNull();
        run.Picks.Profile!.Name.ShouldBe("team");
        run.Picks.Profile.Repository.ShouldBe("acme/shop");
        run.Picks.Profile.Commit.ShouldBe("abc1234");
        run.Picks.Profile.IsOwn.ShouldBeFalse();
        run.Picks.Writer.From.ShouldBe(ValueSource.Profile);
        run.Picks.LevelFrom.ShouldBe(ValueSource.Profile);
        run.Level.ShouldBe(ReviewLevels.StrictName);
    }

    [Fact]
    public async Task StartAsync_AnOwnProfile_StoresItAsTheStartersOwnAndEachSource()
    {
        var found = new HowARunGoesFound(
            new FoundProfile(
                new ProfileUsed { Name = "mine", AskedFor = "mine", IsOwn = true },
                new HowARunGoes
                {
                    Writer = new RolePick { Agent = "claude" },
                    Level = ReviewLevels.StrictName,
                },
                []),
            null,
            null,
            null);

        var source = Substitute.For<IHowARunGoesSource>();
        source.FindAsync(
                Arg.Any<string>(),
                Arg.Any<string?>(),
                Arg.Any<int?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(found);

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request(level: ""),
            howARunGoes: source);

        run.Picks!.Profile!.Name.ShouldBe("mine");
        run.Picks.Profile.IsOwn.ShouldBeTrue();
        run.Picks.Profile.Repository.ShouldBeNull();
        run.Picks.Writer.From.ShouldBe(ValueSource.OwnProfile);
        run.Picks.LevelFrom.ShouldBe(ValueSource.OwnProfile);
        run.Picks.ReviewRoundsFrom.ShouldBe(ValueSource.ShippedProfile);
        run.Level.ShouldBe(ReviewLevels.StrictName);
    }

    [Fact]
    public async Task StartAsync_NoChoicesAndAnOwnDefault_RunsWithTheOwnDefault()
    {
        var own = Substitute.For<IRunProfileStore>();
        own.Read().Returns(new OwnRunProfiles(
            "C:/user/.kncode/settings.json",
            [
                new OwnRunProfile(
                    "mine",
                    new HowARunGoes
                    {
                        Writer = new RolePick { Agent = "claude", Model = "haiku" },
                        Level = ReviewLevels.StrictName,
                    },
                    []),
            ],
            "mine",
            null));

        var agents = Substitute.For<IAgentHarnessRegistry>();
        agents.Names.Returns(["claude", "opencode"]);

        var listed = new FixedListedProjects();
        var files = Substitute.For<IRepositoryFiles>();
        var source = new HowARunGoesSource(
            listed,
            new ListedBoards(listed, new BoardOptions()),
            new ProfileLookup(files),
            own,
            agents);

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request(level: ""),
            howARunGoes: source);

        run.Picks!.Profile!.Name.ShouldBe("mine");
        run.Picks.Profile.IsOwn.ShouldBeTrue();
        run.Picks.Writer.Model.ShouldBe("haiku");
        run.Picks.Writer.From.ShouldBe(ValueSource.OwnProfile);
        run.Level.ShouldBe(ReviewLevels.StrictName);
        files.ShouldHaveReceivedNoCallsBut();
    }

    [Fact]
    public async Task StartAsync_AProfileWithAJudgeAndLimits_RecordsWhereEachCameFrom()
    {
        var found = new HowARunGoesFound(
            new FoundProfile(
                new ProfileUsed
                {
                    Name = "team",
                    Repository = "acme/shop",
                    Commit = "abc1234",
                    AskedFor = "team",
                },
                new HowARunGoes
                {
                    Judge = new RolePick { Agent = "claude", Model = "haiku" },
                    ReviewRounds = 7,
                    CheckFixes = 2,
                },
                []),
            null,
            null,
            "C:/one/.kncode/settings.local.json");

        var source = Substitute.For<IHowARunGoesSource>();
        source.FindAsync(
                Arg.Any<string>(),
                Arg.Any<string?>(),
                Arg.Any<int?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(found);

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), howARunGoes: source);

        run.Picks!.JudgeFrom.ShouldBe(ValueSource.Profile);
        run.Picks.ReviewRoundsFrom.ShouldBe(ValueSource.Profile);
        run.Picks.CheckFixesFrom.ShouldBe(ValueSource.Profile);
        run.Picks.ConflictRoundsFrom.ShouldBe(ValueSource.ShippedProfile);
    }

    [Fact]
    public async Task StartAsync_AProfileValueTheToolCannotRun_RefusesWithTheProfileNamed()
    {
        var found = new HowARunGoesFound(
            new FoundProfile(
                new ProfileUsed
                {
                    Name = "team",
                    Repository = "acme/shop",
                    Commit = "abc1234",
                    AskedFor = "team",
                },
                new HowARunGoes { Writer = new RolePick { Agent = "no-such-agent" } },
                []),
            null,
            null,
            null);

        var source = Substitute.For<IHowARunGoesSource>();
        source.FindAsync(
                Arg.Any<string>(),
                Arg.Any<string?>(),
                Arg.Any<int?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(found);

        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithHowARunGoes(source)
                .Build();

            var refused = await Should.ThrowAsync<ArgumentException>(
                () => coordinator.StartAsync(Request()));

            refused.Message.ShouldContain("no-such-agent");
            refused.Message.ShouldContain("from the profile 'team' in acme/shop at abc1234");
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_AProfileChangedAfterStart_KeepsTheRunsValuesThroughItsRetry()
    {
        var first = new HowARunGoesFound(
            new FoundProfile(
                new ProfileUsed
                {
                    Name = "team",
                    Repository = "acme/shop",
                    Commit = "abc1234",
                    AskedFor = "team",
                },
                new HowARunGoes
                {
                    Writer = new RolePick { Agent = "claude" },
                    Level = ReviewLevels.StrictName,
                    ReviewRounds = 7,
                    Judge = new RolePick { Agent = "claude", Model = "haiku" },
                },
                []),
            null,
            null,
            null);

        var second = new HowARunGoesFound(
            new FoundProfile(
                new ProfileUsed
                {
                    Name = "other",
                    Repository = "acme/shop",
                    Commit = "def5678",
                    AskedFor = "other",
                },
                new HowARunGoes
                {
                    Writer = new RolePick { Agent = "opencode" },
                    Level = ReviewLevels.MinimalName,
                    ReviewRounds = 2,
                },
                []),
            null,
            null,
            null);

        var source = Substitute.For<IHowARunGoesSource>();
        source.FindAsync(
                Arg.Any<string>(),
                Arg.Any<string?>(),
                Arg.Any<int?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(first);

        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps((run, position) =>
                run.Steps[position].Name == "Edit" && run.Steps[position].Attempt == 1
                    ? new AgentStepResult { Succeeded = false, Detail = "The edit step failed." }
                    : PretendSteps.Fine(run.Steps[position].Name));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithHowARunGoes(source)
                .Build();

            var started = await coordinator.StartAsync(Request(level: ""));
            var failed = await AtRest(store, started.Id, run => run.State is RunState.Failed);

            failed.Picks!.Profile!.Name.ShouldBe("team");
            failed.Level.ShouldBe(ReviewLevels.StrictName);
            failed.Judge!.Model.ShouldBe("haiku");
            failed.Steps.Where(step => step.Name == "Review").ShouldAllBe(step => step.MaxFixes == 7);

            source.FindAsync(
                    Arg.Any<string>(),
                    Arg.Any<string?>(),
                    Arg.Any<int?>(),
                    Arg.Any<string?>(),
                    Arg.Any<CancellationToken>())
                .Returns(second);

            (await coordinator.RetryAsync(failed.Id))!.Succeeded.ShouldBeTrue();
            var retried = await WaitForEnd(store, failed.Id);

            retried.Picks!.Profile!.Name.ShouldBe("team");
            retried.Level.ShouldBe(ReviewLevels.StrictName);
            retried.Judge!.Model.ShouldBe("haiku");
            retried.Steps.Where(step => step.Name == "Review").ShouldAllBe(step => step.MaxFixes == 7);

            await source.Received(1).FindAsync(
                Arg.Any<string>(),
                Arg.Any<string?>(),
                Arg.Any<int?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>());

            await Discarded(coordinator, failed.Id);
        });
    }
}
