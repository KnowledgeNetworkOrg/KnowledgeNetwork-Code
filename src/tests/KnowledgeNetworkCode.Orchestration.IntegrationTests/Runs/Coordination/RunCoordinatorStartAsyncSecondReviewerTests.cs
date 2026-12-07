using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

/// <summary>The second reviewer's question reaching one decision the person answers (ADR-013 A4, A5).</summary>
public sealed class RunCoordinatorStartAsyncSecondReviewerTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_OnlyTheSecondReviewerFlags_AsksOneQuestionThatNamesIt()
    {
        // A question the second reviewer raised really reaches the stored decision, numbered and
        // named so the person can tell who asked.
        var steps = ReviewedByTwo((role, count, fine) =>
            role == ReviewerRole.Second ? fine with { Flag = Unrecorded } : fine);

        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .Build();

            var started = await coordinator.StartAsync(Request(ReviewLevels.BalancedName));
            var waiting = await WaitForDecide(store, started.Id);
            var decide = waiting.Steps.Single(step => step.Name == "Decide");

            decide.Detail.ShouldBe(LoopRules.ReviewersAskSentence);
            decide.Concerns.ShouldNotBeNull().ShouldHaveSingleItem().Sentence.ShouldBe(
                "Second reviewer: adr: May I change the record?");

            await Cleared(coordinator, started.Id);
        });
    }
}
