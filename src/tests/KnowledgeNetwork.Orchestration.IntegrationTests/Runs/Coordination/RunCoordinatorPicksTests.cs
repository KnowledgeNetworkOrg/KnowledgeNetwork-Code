using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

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
}
