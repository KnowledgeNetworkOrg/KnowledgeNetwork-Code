using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

/// <summary>Which runs wait, which hold a place under the limit, and the order the waiting start in.</summary>
public sealed class RunQueueingTests
{
    [Fact]
    public void IsQueued_OnlyARunNotYetStarted_IsQueued()
    {
        RunQueueing.IsQueued(Queued()).ShouldBeTrue();
        RunQueueing.IsQueued(RunBuilder.Usual().Build().Starting(0)).ShouldBeFalse();
        RunQueueing.IsQueued(Ended()).ShouldBeFalse();
    }

    [Theory]
    [InlineData("queued", false)]
    [InlineData("ended", false)]
    [InlineData("paused", true)]
    [InlineData("working", true)]
    [InlineData("idle", true)]
    public void HoldsAPlace_OnlyARunStartedAndNotEnded_HoldsOne(string state, bool expected)
    {
        var run = state switch
        {
            "queued" => Queued(),
            "ended" => Ended(),
            "paused" => RunBuilder.Usual().Build().Paused(1),
            "working" => RunBuilder.Usual().Build().Starting(0),
            _ => RunBuilder.Usual().Build().Succeeded(0, "Copied the repository and cut a branch."),
        };

        RunQueueing.HoldsAPlace(run).ShouldBe(expected);
    }

    [Fact]
    public void PlacesTaken_MixedRuns_CountsOnlyThoseHoldingAPlace()
    {
        var stored = new[]
        {
            Queued(),
            Ended(),
            RunBuilder.Usual().Build().Paused(1),
            RunBuilder.Usual().Build().Starting(0),
        };

        RunQueueing.PlacesTaken(stored).ShouldBe(2);
    }

    [Fact]
    public void QueuedOldestFirst_MixedRuns_ListsOnlyWaitingRunsOldestFirst()
    {
        var now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        var stored = new[]
        {
            RunBuilder.Usual().Identified("eeeeeeee").StartedAt(now.AddMinutes(-5)).Build()
                .Failed(0, "The repository could not be copied."),
            RunBuilder.Usual().Identified("cccccccc").StartedAt(now.AddMinutes(-1)).Build(),
            RunBuilder.Usual().Identified("bbbbbbbb").StartedAt(now.AddMinutes(-3)).Build().Starting(0),
            RunBuilder.Usual().Identified("dddddddd").StartedAt(now.AddMinutes(-2)).Build(),
            RunBuilder.Usual().Identified("aaaaaaaa").StartedAt(now.AddMinutes(-3)).Build(),
        };

        RunQueueing.QueuedOldestFirst(stored).Select(run => run.Id).ShouldBe(
            ["aaaaaaaa", "dddddddd", "cccccccc"]);
    }

    [Fact]
    public void QueuedOldestFirst_SameStartTime_OrdersByRunId()
    {
        var same = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        var stored = new[]
        {
            RunBuilder.Usual().Identified("bbbbbbbb").StartedAt(same).Build(),
            RunBuilder.Usual().Identified("aaaaaa01").StartedAt(same).Build(),
            RunBuilder.Usual().Identified("cccccccc").StartedAt(same.AddMinutes(1)).Build(),
        };

        RunQueueing.QueuedOldestFirst(stored).Select(run => run.Id).ShouldBe(
            ["aaaaaa01", "bbbbbbbb", "cccccccc"]);
    }

    [Fact]
    public void StartOrQueue_OneWaitingWithRoomToSpare_QueuesTheNewRunAndOffersTheWaitingOneFirst()
    {
        var waiting = RunBuilder.Usual().Identified("bbbbbbbb").Build();
        var newRun = RunBuilder.Usual().Identified("aaaaaaaa").Build();

        var store = Substitute.For<IRunStore>();
        store.All().Returns([waiting]);

        // Both start values answer, so a run that starts by mistake is caught by the check that it
        // was stored waiting, not by a log line reading a null stand-in.
        store.Add(Arg.Any<Run>(), Arg.Any<bool>()).Returns(call => call.Arg<Run>());

        var queueing = new RunQueueing(
            store,
            new FixedOptions<RunOptions>(new RunOptions { RunsAtOnce = 2 }),
            new FakeTimeProvider(),
            NullLogger<RunQueueing>.Instance);

        var started = new List<string>();
        var offered = new List<string>();

        var result = queueing.StartOrQueue(
            newRun,
            started.Add,
            id =>
            {
                offered.Add(id);

                return false;
            },
            CancellationToken.None);

        store.Received(1).Add(newRun, false);
        started.ShouldBeEmpty();
        offered.ShouldBe([waiting.Id]);
        result.ShouldBeSameAs(newRun);
    }

    private static Run Queued() => RunBuilder.Usual().Build();

    private static Run Ended() =>
        RunBuilder.Usual().Build().Failed(0, "The repository could not be copied.");
}
