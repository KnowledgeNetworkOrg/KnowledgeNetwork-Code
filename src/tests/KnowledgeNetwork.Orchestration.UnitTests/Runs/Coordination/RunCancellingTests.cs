using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.Coordination;

/// <summary>When a run may still be cancelled.</summary>
public sealed class RunCancellingTests
{
    private const string Ended = "This run has already ended, so there is nothing to cancel.";

    private const string Publishing =
        "This run has started publishing its work, which is short, so it is left to finish: "
        + "publishing half of the work would be worse.";

    [Fact]
    public void Uncancellable_NoRun_RefusesAsEnded() =>
        RunCancelling.Uncancellable(null).ShouldBe(Ended);

    [Fact]
    public void Uncancellable_EndedRun_RefusesAsEnded() =>
        RunCancelling.Uncancellable(RunBuilder.Usual().Build().Failed(2, "The edit step failed.")).ShouldBe(Ended);

    [Fact]
    public void Uncancellable_FinishedRun_RefusesAsEndedNotAsPublishing()
    {
        // Every step of a finished run is done, so the ended check must come before the publishing one.
        var run = Enumerable.Range(0, 6).Aggregate(
            RunBuilder.Usual().Build(), (run, position) => run.Succeeded(position, "Done."));

        RunCancelling.Uncancellable(run).ShouldBe(Ended);
    }

    [Fact]
    public void Uncancellable_PublishingHasBegun_RefusesAsPublishing() =>
        RunCancelling.Uncancellable(RunBuilder.Usual().Build().Starting(5)).ShouldBe(Publishing);

    [Fact]
    public void Uncancellable_LastStepWaiting_AllowsTheCancel() =>
        RunCancelling.Uncancellable(RunBuilder.Usual().Build()).ShouldBeNull();

    [Fact]
    public void Uncancellable_AnEarlierStepRunningWhileTheLastWaits_AllowsTheCancel() =>
        RunCancelling.Uncancellable(RunBuilder.Usual().Build().Starting(2)).ShouldBeNull();

    [Fact]
    public void Uncancellable_ResumedLandWaitingAtItsTrial_AllowsTheCancel()
    {
        var run = RunBuilder.Usual().Build()
            .WithStep(5, step => step with { Attempt = 2, StartedAt = DateTimeOffset.UtcNow });

        RunCancelling.Uncancellable(run).ShouldBeNull();
    }
}
