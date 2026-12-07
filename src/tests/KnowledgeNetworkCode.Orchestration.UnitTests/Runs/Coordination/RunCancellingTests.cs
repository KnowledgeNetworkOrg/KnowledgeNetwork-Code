using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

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

    [Fact]
    public async Task CancelHeldAsync_PublishingStartedAfterTheFirstCheck_RefusesAndLeavesTheAttemptAlone()
    {
        // Landing started between the two checks, so the second check, made under the attempt's
        // lock, must refuse rather than let the cancel through.
        var waiting = RunBuilder.Usual().Build();
        var publishing = waiting.Starting(5);
        var id = waiting.Id;

        var store = Substitute.For<IRunStore>();
        store.Find(id).Returns(waiting, publishing);

        var steps = Substitute.For<IAgentStepRunner>();
        var events = Substitute.For<IRunEventHub>();
        var moves = new StepMoveRecording(store, events, NullLogger<StepMoveRecording>.Instance);
        var upkeep = new DraftPullRequestUpkeep(
            store,
            Substitute.For<ITaskBriefBuilder>(),
            Substitute.For<IStepCommits>(),
            Substitute.For<IPullRequestClient>(),
            new PullRequestWords(Substitute.For<IStepCommits>(), NullLogger<PullRequestWords>.Instance),
            NullLogger<DraftPullRequestUpkeep>.Instance);
        var live = new LiveAttempts(store, TimeProvider.System);

        var cancelling = new RunCancelling(
            store,
            steps,
            moves,
            upkeep,
            events,
            live,
            new FixedOptions<RunOptions>(new RunOptions()),
            TimeProvider.System,
            NullLogger<RunCancelling>.Instance);

        live.TryHoldWriter(id).ShouldBeTrue();

        var offered = 0;

        var result = await cancelling.CancelHeldAsync(id, () => offered++, CancellationToken.None);

        result.ShouldNotBeNull();
        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldBe(Publishing);

        await steps.DidNotReceive().RecordCancelAsync(
            Arg.Any<Run>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        store.DidNotReceive().Move(
            Arg.Any<string>(),
            Arg.Any<int>(),
            Arg.Any<StepEvent>(),
            Arg.Any<string?>(),
            Arg.Any<string?>(),
            Arg.Any<Func<Run, Run>?>());

        live.TryGet(id, out var attempt).ShouldBeTrue();
        attempt!.Cancelling.ShouldBeFalse();
        attempt.Source.IsCancellationRequested.ShouldBeFalse();

        live.TryHoldWriter(id).ShouldBeTrue();
        offered.ShouldBe(1);
    }
}
