using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorWriterSlotTests : RunCoordinatorTestsBase
{
    /// <summary>
    /// The six buttons a person presses on a run. The busy theory and the reflection test both read
    /// it, so neither can gain a button the other misses.
    /// </summary>
    public static IEnumerable<object[]> PersonButtons =>
        new[] { "Answer", "Cancel", "Retry", "Resume", "Discard", "Merge" }
            .Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(PersonButtons))]
    public async Task WithWriterSlotAsync_EachButtonWhileAnAnswerHoldsTheRun_SaysTheOneBusySentence(
        string button)
    {
        await WithFreshStore(async store =>
        {
            var start = new TaskCompletionSource();
            var release = new TaskCompletionSource();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithPersonSteps(new HoldingPersonSteps(start, release.Task))
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForDecide(store, started.Id);

            var answering = coordinator.AnswerAsync(started.Id, "Go again.", DecideAnswer.ContinueWithFeedback);

            await start.Task.WaitAsync(TestWaits.StuckAfter);

            var refused = await Press(button, coordinator, started.Id);

            refused.ShouldNotBeNull();
            refused.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldBe(PersonActionResult.Busy.Detail);

            release.SetResult();

            (await answering)!.Succeeded.ShouldBeTrue();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public void WithWriterSlotAsync_EveryButtonOnTheCoordinator_IsInTheBusyTheory()
    {
        var buttons = typeof(IRunCoordinator)
            .GetMethods()
            .Where(method => method.ReturnType == typeof(Task<PersonActionResult?>))
            .Select(method => method.Name.EndsWith("Async", StringComparison.Ordinal)
                ? method.Name[..^"Async".Length]
                : method.Name)
            .Order(StringComparer.Ordinal)
            .ToList();

        buttons.ShouldBe(PersonButtons
            .Select(row => (string)row[0])
            .Order(StringComparer.Ordinal)
            .ToList());
    }

    private static Task<PersonActionResult?> Press(string button, RunCoordinator coordinator, string id) =>
        button switch
        {
            "Answer" => coordinator.AnswerAsync(id, "Go again.", DecideAnswer.ContinueWithFeedback),
            "Cancel" => coordinator.CancelAsync(id),
            "Retry" => coordinator.RetryAsync(id),
            "Resume" => coordinator.ResumeAsync(id),
            "Discard" => coordinator.DiscardAsync(id),
            "Merge" => coordinator.MergeAsync(id),
            _ => throw new ArgumentOutOfRangeException(nameof(button), button, "Not a person's button."),
        };
}
