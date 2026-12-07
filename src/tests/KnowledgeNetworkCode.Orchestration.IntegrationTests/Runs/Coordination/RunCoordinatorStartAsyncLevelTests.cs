using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorStartAsyncLevelTests : RunCoordinatorTestsBase
{
    [Theory]
    [InlineData(null, ReviewLevels.BalancedName)]
    [InlineData(ReviewLevels.StrictName, ReviewLevels.StrictName)]
    public async Task StartAsync_LevelGivenOrNot_KeepsTheLevelThePersonPicked(
        string? level, string expected)
    {
        var run = await RunToCompletion(Reviewing(ReviewVerdict.Pass), request: Request(level));

        run.Level.ShouldBe(expected);
    }

    [Fact]
    public async Task StartAsync_UnknownLevel_IsRefused()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store).Build();

            var refused = await Should.ThrowAsync<ArgumentException>(
                () => coordinator.StartAsync(Request("Sometimes")));

            refused.Message.ShouldContain("Unknown review level 'Sometimes'", Case.Sensitive);
            store.All().ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_LevelThroughADecisionAndARetry_KeepsIt()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .Build();

            var started = await coordinator.StartAsync(Request(ReviewLevels.StrictName));
            var pausedAt = await WaitForDecide(store, started.Id);

            pausedAt.Level.ShouldBe(ReviewLevels.StrictName);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded.ShouldBeTrue();

            await WaitUntilNoPassUnderWay(coordinator);

            (await coordinator.CancelAsync(started.Id))!.Succeeded.ShouldBeTrue();
            (await coordinator.RetryAsync(started.Id))!.Succeeded.ShouldBeTrue();

            store.Find(started.Id)!.Level.ShouldBe(ReviewLevels.StrictName);

            await WaitUntil(
                store,
                started.Id,
                run => run.CurrentPosition is { } at
                    && run.Steps[at].Name == "Decide"
                    && run.Steps[at].State == RunStepState.Waiting
                    && run.Steps[at].StartedAt is not null);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.Level.ShouldBe(ReviewLevels.StrictName);

            await Cleared(coordinator, started.Id);
        });
    }
}
