using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorPicksTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_AfterADecisionAndARetry_KeepsTheStoredPicks()
    {
        // A decision and a retry never re-choose: the run keeps the picks it started with.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithAgents(BothAgents())
                .WithAgentModels(BothListed())
                .Build();

            var paused = await PausedAtADecide(
                coordinator,
                store,
                Request() with
                {
                    Agent = "claude",
                    Reviewer = "claude",
                    CompactAt = 200_000,
                    ReviewerCompactAt = 400_000,
                    SecondReviewerCompactAt = 600_000,
                });
            var picks = paused.Picks;

            picks.ShouldNotBeNull();
            picks!.Writer.CompactAt.ShouldBe(200_000);
            picks.Reviewer.CompactAt.ShouldBe(400_000);
            picks.SecondReviewer.CompactAt.ShouldBe(600_000);
            store.Find(paused.Id)!.Picks.ShouldBe(picks);

            await WaitUntilNoPassUnderWay(coordinator);
            (await coordinator.CancelAsync(paused.Id))!.Succeeded.ShouldBeTrue();
            (await coordinator.RetryAsync(paused.Id))!.Succeeded.ShouldBeTrue();

            store.Find(paused.Id)!.Picks.ShouldBe(picks);

            (await coordinator.AnswerAsync(paused.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, paused.Id);

            finished.Picks.ShouldBe(picks);

            await Cleared(coordinator, paused.Id);
        });
    }

    [Fact]
    public async Task StartAsync_SignedIn_StoresTheLogin()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithSignIn(SignIn(" octocat "))
                .Build();

            var started = await coordinator.StartAsync(Request());

            started.Picks.ShouldNotBeNull();
            started.Picks!.StartedBy.ShouldBe("octocat");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_SignInUnreadable_StartsWithNoLogin()
    {
        await WithFreshStore(async store =>
        {
            var signIn = Substitute.For<IForgeSignIn>();
            signIn.LoginAsync(Arg.Any<CancellationToken>())
                .Returns<Task<string>>(_ => throw new GitHubCliException("GitHub did not give a login."));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithSignIn(signIn)
                .Build();

            var started = await coordinator.StartAsync(Request());

            started.Picks.ShouldNotBeNull();
            started.Picks!.StartedBy.ShouldBeNull();

            await Cleared(coordinator, started.Id);
        });
    }

    private static IForgeSignIn SignIn(string login)
    {
        var signIn = Substitute.For<IForgeSignIn>();
        signIn.LoginAsync(Arg.Any<CancellationToken>()).Returns(login);

        return signIn;
    }
}
