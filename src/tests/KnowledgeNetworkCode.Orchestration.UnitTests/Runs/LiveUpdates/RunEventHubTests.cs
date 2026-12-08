using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.LiveUpdates;

/// <summary>
/// What the run event hub promises: a late watcher catches up, a live one is not left waiting
/// forever, and a slow one is dropped rather than allowed to stall everyone else.
/// </summary>
/// <remarks>
/// What actually publishes into a real hub while an agent runs is the agent step
/// runner's tests' business. This file's subject is the hub alone, the same way <c>StreamingProcessRunnerTests</c>
/// tests the process runner without a real program behind it.
/// </remarks>
public sealed class RunEventHubTests
{
    [Fact]
    public async Task WatchAsync_LateWatcher_ReplaysBacklogInOrder()
    {
        var hub = new RunEventHub();
        const string runId = "aaaaaaaa";

        hub.Publish(runId, 1, "Plan", new AgentSaid("first"));
        hub.Publish(runId, 1, "Plan", new AgentSaid("second"));

        // Closed so the watch below ends on its own once the backlog is replayed, rather than
        // sitting and waiting for a live tail this test has no more events for.
        hub.Close(runId);

        var replayed = new List<RunPublishedEvent>();

        await foreach (var next in hub.WatchAsync(runId))
        {
            replayed.Add(next);
        }

        replayed.Count.ShouldBe(2);
        replayed.Select(e => Text(e)).ShouldBe(["first", "second"]);
        replayed.Select(e => e.Sequence).ShouldBe([1, 2]);
    }

    [Fact]
    public async Task WatchAsync_PublishedWhileWatching_ReceivesEvents()
    {
        // The point of the whole card: a tab watching a run sees it happen rather than only
        // catching up once it is over.
        var hub = new RunEventHub();
        const string runId = "bbbbbbbb";

        var enumerator = hub.WatchAsync(runId).GetAsyncEnumerator();

        try
        {
            // The watcher is registered before this first move returns, so anything published after
            // it is a live tail rather than a replay of the backlog.
            var first = enumerator.MoveNextAsync().AsTask();

            hub.Publish(runId, 2, "Edit", new AgentSaid("live one"));
            hub.Publish(runId, 2, "Edit", new AgentSaid("live two"));

            var received = new List<RunPublishedEvent>();

            (await Moved(first)).ShouldBeTrue();
            received.Add(enumerator.Current);

            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeTrue();
            received.Add(enumerator.Current);

            received.Select(Text).ShouldBe(["live one", "live two"]);
        }
        finally
        {
            await Disposed(enumerator);
        }
    }

    [Fact]
    public async Task Close_WatcherWaiting_EndsWatch()
    {
        var hub = new RunEventHub();
        const string runId = "cccccccc";

        var enumerator = hub.WatchAsync(runId).GetAsyncEnumerator();

        try
        {
            var waiting = enumerator.MoveNextAsync().AsTask();

            hub.Close(runId);

            // If Close did not reach an already-waiting watcher, this would hang rather than fail.
            (await Moved(waiting)).ShouldBeFalse();
        }
        finally
        {
            await Disposed(enumerator);
        }
    }

    [Fact]
    public async Task WatchAsync_WatcherStopsReading_DropsWatcher()
    {
        // The policy the card asks to be stated rather than defaulted into. Proven two ways at
        // once: the publisher below must return promptly regardless of how far behind the watcher
        // falls, and the watcher's own subscription must end on its own rather than being left to
        // grow without bound.
        var hub = new RunEventHub();
        const string runId = "dddddddd";

        var enumerator = hub.WatchAsync(runId).GetAsyncEnumerator();

        try
        {
            // Registers the watcher. One event is enough to complete this call — from here on
            // nothing reads the subscription again, standing in for a browser tab that stopped
            // listening without closing the connection.
            var registering = enumerator.MoveNextAsync().AsTask();

            hub.Publish(runId, 1, "Plan", new AgentSaid("first"));

            (await Moved(registering)).ShouldBeTrue();

            var publishing = Task.Run(() =>
            {
                for (var i = 0; i < 10_000; i++)
                {
                    hub.Publish(runId, 1, "Plan", new AgentSaid($"line {i}"));
                }
            });

            await publishing.WaitAsync(TestWaits.StuckAfter);

            // Drains whatever the dropped watcher's queue was still holding. If it were never
            // dropped this would never return, because nothing else will ever close the run.
            var drainTask = Task.Run(async () =>
            {
                var count = 1; // the one already delivered above

                while (await enumerator.MoveNextAsync())
                {
                    count++;
                }

                return count;
            });

            var total = await Moved(drainTask);

            (total < 10_001).ShouldBeTrue($"expected the watcher to be cut off well short of everything published, got {total}");
        }
        finally
        {
            await Disposed(enumerator);
        }
    }

    [Fact]
    public async Task Close_NothingPublished_EndsWatch()
    {
        // Covers a run that fails before an agent step ever runs — prepare, say. Nothing was ever
        // published, but a browser asking to watch it must still be told there is nothing coming
        // rather than left waiting on a stream that was never opened.
        var hub = new RunEventHub();
        const string runId = "eeeeeeee";

        hub.Close(runId);

        var replayed = new List<RunPublishedEvent>();

        using var stop = new CancellationTokenSource(TestWaits.StuckAfter);

        await foreach (var next in hub.WatchAsync(runId).WithCancellation(stop.Token))
        {
            replayed.Add(next);
        }

        replayed.ShouldBeEmpty();
    }

    [Fact]
    public async Task Reopen_ClosedRun_DeliversWhatIsPublishedNext()
    {
        // A retried run's transcript was closed at its ending. Reopening lets the next attempt's
        // events through again, and the backlog from before the ending is kept.
        var hub = new RunEventHub();
        const string runId = "ffffffff";

        hub.Publish(runId, 1, "Plan", new AgentSaid("before"));
        hub.Close(runId);

        hub.Reopen(runId);

        hub.Publish(runId, 2, "Edit", new AgentSaid("after"));
        hub.Close(runId);

        var seen = new List<RunPublishedEvent>();

        await foreach (var next in hub.WatchAsync(runId))
        {
            seen.Add(next);
        }

        seen.Select(Text).ShouldBe(["before", "after"]);
    }

    [Fact]
    public void Published_ThreeEvents_ReturnsThree()
    {
        var hub = new RunEventHub();
        const string runId = "11111111";

        hub.Publish(runId, 1, "Plan", new AgentSaid("one"));
        hub.Publish(runId, 1, "Plan", new AgentSaid("two"));
        hub.Publish(runId, 1, "Plan", new AgentSaid("three"));

        hub.Published(runId).ShouldBe(3);
        hub.Published(runId, 1).ShouldBe(3);
        hub.Published(runId, 2).ShouldBe(0);
    }

    [Fact]
    public void Published_NothingPublished_ReturnsZero()
    {
        var hub = new RunEventHub();

        hub.Published("22222222").ShouldBe(0);
    }

    [Fact]
    public void Published_AfterClose_StillCounts()
    {
        // A run answered after a restart publishes into a stream the startup visit closed, and its
        // agent is not silent.
        var hub = new RunEventHub();
        const string runId = "33333333";

        hub.Publish(runId, 1, "Plan", new AgentSaid("before close"));
        hub.Close(runId);
        hub.Publish(runId, 1, "Plan", new AgentSaid("after close"));

        hub.Published(runId).ShouldBe(2);
    }

    [Fact]
    public async Task Publish_Always_StampsTheEventFromTheHubsClock()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var hub = new RunEventHub(time);
        const string runId = "44444444";

        hub.Publish(runId, 1, "Plan", new AgentSaid("hello"));
        hub.Close(runId);

        var published = new List<RunPublishedEvent>();

        await foreach (var next in hub.WatchAsync(runId))
        {
            published.Add(next);
        }

        published.ShouldHaveSingleItem().At.ShouldBe(time.GetUtcNow());
    }

    private static async Task<T> Moved<T>(Task<T> move)
    {
        try
        {
            return await move.WaitAsync(TestWaits.StuckAfter);
        }
        catch (TimeoutException)
        {
            throw new ShouldAssertException(
                $"The watcher was stuck: the run event hub did not reach it within {TestWaits.StuckAfter.TotalMinutes} minutes.");
        }
    }

    private static async Task Disposed(IAsyncEnumerator<RunPublishedEvent> enumerator)
    {
        try
        {
            await enumerator.DisposeAsync();
        }
        catch (NotSupportedException)
        {
            // TestState arrives only after the test has finished, too late for this tidy-up. A move
            // still suspended means the test did not await it, so it failed and the stuck message is
            // already the failure a person sees; the move waits on a stream this hub forgets anyway.
        }
    }

    private static string Text(RunPublishedEvent published) => published.Event.ShouldBeOfType<AgentSaid>().Text;
}
