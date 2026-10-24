using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorPicksTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_NoSecondReviewer_PicksAModelNeitherTheWriterNorTheJourneyReviewerHas()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(
                    Listed("claude", "sonnet", "sonnet", "opus"),
                    Listed("opencode", "only", "only")))
                .Build();

            var started = await coordinator.StartAsync(Request() with
            {
                Agent = "claude",
                Model = "sonnet",
                Reviewer = "opencode",
                ReviewerModel = "only",
            });

            started.Picks.ShouldNotBeNull();
            (started.Picks!.SecondReviewer.Agent, started.Picks.SecondReviewer.Model).ShouldBe(("claude", "opus"));

            await WaitForEnd(store, started.Id);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_NoSecondReviewerAndNoModelPassOneFits_TakesAModelOtherThanTheJourneyReviewers()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(
                    Listed("claude", "sonnet", "sonnet"),
                    Listed("opencode", "only", "only")))
                .Build();

            var started = await coordinator.StartAsync(Request() with
            {
                Agent = "claude",
                Model = "sonnet",
                Reviewer = "opencode",
                ReviewerModel = "only",
            });

            started.Picks.ShouldNotBeNull();
            (started.Picks!.SecondReviewer.Agent, started.Picks.SecondReviewer.Model).ShouldBe(("claude", "sonnet"));

            await WaitForEnd(store, started.Id);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AgentsDefaultIsTheJourneyReviewers_TakesItsFirstOtherModel()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(
                    Listed("claude", "haiku", "haiku"),
                    Listed("opencode", "sonnet", "sonnet", "other")))
                .Build();

            var started = await coordinator.StartAsync(Request() with
            {
                Agent = "claude",
                Model = "haiku",
                Reviewer = "opencode",
                ReviewerModel = "sonnet",
            });

            started.Picks.ShouldNotBeNull();
            (started.Picks!.SecondReviewer.Agent, started.Picks.SecondReviewer.Model).ShouldBe(("opencode", "other"));

            await WaitForEnd(store, started.Id);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_OneAgentWithOneModel_UsesItForTheSecondReviewerToo()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(Listed("claude", "only", "only")))
                .Build();

            var started = await coordinator.StartAsync(Request() with { Agent = "claude", Model = "only" });

            started.Picks.ShouldNotBeNull();
            (started.Picks!.SecondReviewer.Agent, started.Picks.SecondReviewer.Model).ShouldBe(("claude", "only"));

            await WaitForEnd(store, started.Id);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_BothReviewersTheSameWhileAnotherModelCanRun_StartsAndRecordsTheSecondRole()
    {
        var run = await RunToCompletion(
            ReviewedByTwo((role, count, fine) => fine),
            request: Request(ReviewLevels.BalancedName) with
            {
                Agent = "claude",
                Model = "sonnet",
                Reviewer = "claude",
                ReviewerModel = "sonnet",
                SecondReviewer = "claude",
                SecondReviewerModel = "sonnet",
            },
            agents: BothAgents(),
            agentModels: new PretendAgentModels(Listed("claude", "sonnet", "sonnet", "opus")));

        run.Picks.ShouldNotBeNull();

        var picks = run.Picks!;

        picks.Reviewer.ShouldBe(new AgentPick { Agent = "claude", Model = "sonnet", Effort = "xhigh" });
        picks.SecondReviewer.ShouldBe(picks.Reviewer);

        var second = run.Steps[5];

        (second.ReviewerRole, second.Agent, second.Model).ShouldBe(
            (ReviewerRole.Second, "claude", "sonnet"));
        run.State.ShouldBe(RunState.Finished);
    }

    [Fact]
    public async Task StartAsync_BothReviewersDefaultToTheSameWhileAnotherModelCanRun_Starts()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(Listed("claude", "sonnet", "sonnet", "opus")))
                .Build();

            var started = await coordinator.StartAsync(Request() with
            {
                Agent = "claude",
                Reviewer = "claude",
                SecondReviewer = "claude",
            });

            started.Picks.ShouldNotBeNull();
            started.Picks!.Reviewer.ShouldBe(
                new AgentPick { Agent = "claude", Model = "sonnet", Effort = "xhigh" });
            started.Picks.SecondReviewer.ShouldBe(started.Picks.Reviewer);

            await WaitForEnd(store, started.Id);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_BothReviewersTheSameAndNoOtherModelCanRun_Starts()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(Listed("claude", "only", "only")))
                .Build();

            var started = await coordinator.StartAsync(Request() with
            {
                Agent = "claude",
                Reviewer = "claude",
                SecondReviewer = "claude",
            });

            started.Picks.ShouldNotBeNull();
            (started.Picks!.SecondReviewer.Agent, started.Picks.SecondReviewer.Model).ShouldBe(("claude", "only"));

            await WaitForEnd(store, started.Id);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_NamedSecondReviewerThisToolCannotRun_Refuses()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(BothListed())
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() => coordinator.StartAsync(
                Request() with { SecondReviewer = "absent" }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldContain("Unknown agent 'absent'.", Case.Sensitive);
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_NamedSecondReviewerWithoutTheModel_Refuses()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(BothListed())
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() => coordinator.StartAsync(
                Request() with { SecondReviewer = "claude", SecondReviewerModel = "absent" })))
                .ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldContain("does not offer the model 'absent'", Case.Sensitive);
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_NamedSecondReviewerWithoutTheEffort_Refuses()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(BothListed())
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() => coordinator.StartAsync(
                Request() with { SecondReviewer = "claude", SecondReviewerEffort = "absent" })))
                .ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldContain("does not offer the effort 'absent'", Case.Sensitive);
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_AfterADecisionAndARetry_KeepsTheStoredPicks()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithAgents(BothAgents())
                .WithAgentModels(BothListed())
                .Build();

            var paused = await PausedAtADecide(coordinator, store);
            var picks = paused.Picks;

            picks.ShouldNotBeNull();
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
    public async Task StartAsync_NoSecondReviewerAndTheDefaultFitsButIsNotFirst_TakesTheDefaultAtTheConfiguredEffort()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(
                    Listed("claude", "haiku", "sonnet", "opus", "haiku"),
                    Listed("opencode", "only", "only")))
                .Build();

            var started = await coordinator.StartAsync(Request() with
            {
                Agent = "claude",
                Model = "sonnet",
                Reviewer = "opencode",
                ReviewerModel = "only",
            });

            started.Picks.ShouldNotBeNull();
            started.Picks!.SecondReviewer.ShouldBe(new AgentPick { Agent = "claude", Model = "haiku", Effort = "xhigh" });

            await WaitForEnd(store, started.Id);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_NoSecondReviewerAndAnUnavailableAgentListsAModel_SkipsIt()
    {
        await WithFreshStore(async store =>
        {
            // Listed first and still naming a model, so only the availability rule passes it over.
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(
                    Listed("opencode", "big", "big") with { Available = false, UnavailableReason = "Not signed in." },
                    Listed("claude", "sonnet", "sonnet", "opus")))
                .Build();

            var started = await coordinator.StartAsync(Request() with
            {
                Agent = "claude",
                Model = "sonnet",
                Reviewer = "claude",
                ReviewerModel = "sonnet",
            });

            started.Picks.ShouldNotBeNull();
            (started.Picks!.SecondReviewer.Agent, started.Picks.SecondReviewer.Model).ShouldBe(("claude", "opus"));

            await WaitForEnd(store, started.Id);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_NamedSecondReviewerListedButUnavailable_Refuses()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(
                    Listed("claude", "sonnet", "sonnet", "opus"),
                    Listed("opencode", "big", "big") with { Available = false, UnavailableReason = "Not signed in." }))
                .Build();

            var refused = (await Should.ThrowAsync<ArgumentException>(() => coordinator.StartAsync(Request() with
            {
                Agent = "claude",
                Reviewer = "claude",
                SecondReviewer = "opencode",
            }))).ShouldBeOfType<ArgumentException>();

            refused.Message.ShouldBe("Agent 'opencode' is not available. Not signed in.");
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_BothReviewersTheSameModelSpelledInOtherCase_Starts()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgents(BothAgents())
                .WithAgentModels(new PretendAgentModels(Listed("claude", "sonnet", "sonnet", "opus")))
                .Build();

            var started = await coordinator.StartAsync(Request() with
            {
                Agent = "claude",
                Reviewer = "claude",
                ReviewerModel = "sonnet",
                SecondReviewer = "claude",
                SecondReviewerModel = "SONNET",
            });

            started.Picks.ShouldNotBeNull();
            started.Picks!.Reviewer.Model.ShouldBe("sonnet");
            started.Picks.SecondReviewer.ShouldBe(started.Picks.Reviewer);

            await WaitForEnd(store, started.Id);
            await Cleared(coordinator, started.Id);
        });
    }

    private static AgentEntry Listed(string name, string defaultModel, params string[] models) => new()
    {
        Name = name,
        Available = true,
        Models = models,
        DefaultModel = defaultModel,
        Efforts = ["low", "medium", "high", "xhigh", "max"],
        DefaultEffort = "xhigh",
    };
}
