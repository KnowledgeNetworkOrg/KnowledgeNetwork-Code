using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncCompactionTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_ChosenPoints_StampedOnWriterAndReviewerSteps()
    {
        // A point chosen for a role reaches every step the run stamps for it. The picks keeping it
        // through a decision and a retry are RunCoordinatorPicksTests' business, and the second
        // reviewer has no step at this level.
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with
            {
                Agent = "claude",
                Reviewer = "claude",
                CompactAt = 200_000,
                ReviewerCompactAt = 400_000,
            },
            agents: BothAgents(),
            agentModels: BothListed());

        foreach (var name in new[] { "Plan", "Edit", "Check" })
        {
            Step(run, name).CompactAt.ShouldBe(200_000);
        }

        Step(run, "Review").CompactAt.ShouldBe(400_000);
    }

    [Fact]
    public async Task StartAsync_NoPointsChosen_LeavesTheHarnessSettingOnEveryStepAndPick()
    {
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            request: Request() with { Agent = "claude", Reviewer = "claude" },
            agents: BothAgents(),
            agentModels: BothListed());

        run.Steps.Where(step => step.Performer == RunPerformer.Agent)
            .ShouldAllBe(step => step.CompactAt == null);

        run.Picks.ShouldNotBeNull();
        run.Picks!.Writer.CompactAt.ShouldBeNull();
        run.Picks.Reviewer.CompactAt.ShouldBeNull();
        run.Picks.SecondReviewer.CompactAt.ShouldBeNull();
    }

    [Theory]
    [InlineData("writer", -1)]
    [InlineData("writer", 50_000)]
    [InlineData("writer", 1_000_001)]
    [InlineData("reviewer", 50_000)]
    [InlineData("second reviewer", 1_000_001)]
    public async Task StartAsync_PointOutsideTheRange_IsRefusedBeforeARunIsStored(string role, int point)
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store).Build();

            var request = role switch
            {
                "writer" => Request() with { CompactAt = point },
                "reviewer" => Request() with { ReviewerCompactAt = point },
                _ => Request() with { SecondReviewerCompactAt = point },
            };

            var refused = await Should.ThrowAsync<ArgumentException>(
                () => coordinator.StartAsync(request));

            refused.Message.ShouldBe(
                $"The {role}'s compaction point must be Auto, or between 100k and 1M tokens.");
            store.All().ShouldBeEmpty();
        });
    }
}
