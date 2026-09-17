using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// What the run event hub promises: a late watcher catches up, a live one is not left waiting
/// forever, and a slow one is dropped rather than allowed to stall everyone else.
/// </summary>
/// <remarks>
/// What actually publishes into a real hub while an agent runs is <c>AgentStepRunnerTests</c>'s
/// business. This file's subject is the hub alone, the same way <c>StreamingProcessRunnerTests</c>
/// tests the process runner without a real program behind it.
/// </remarks>
public sealed class RunEventHubTests
{
    [Fact]
    public async Task A_late_watcher_gets_everything_already_published_in_order_before_anything_new()
    {
        var hub = new RunEventHub();
        const string runId = "aaaaaaaa";

        hub.Publish(runId, 1, RunStepName.Understand, new AgentSaid("first"));
        hub.Publish(runId, 1, RunStepName.Understand, new AgentSaid("second"));

        // Closed so the watch below ends on its own once the backlog is replayed, rather than
        // sitting and waiting for a live tail this test has no more events for.
        hub.Close(runId);

        var replayed = new List<RunPublishedEvent>();

        await foreach (var next in hub.WatchAsync(runId))
        {
            replayed.Add(next);
        }

        Assert.Equal(2, replayed.Count);
        Assert.Equal(["first", "second"], replayed.Select(e => Text(e)));
        Assert.Equal([1, 2], replayed.Select(e => e.Sequence));
    }

    [Fact]
    public async Task A_watcher_receives_events_published_while_it_is_watching()
    {
        // The point of the whole card: a tab watching a run sees it happen rather than only
        // catching up once it is over.
        var hub = new RunEventHub();
        const string runId = "bbbbbbbb";

        var received = new List<RunPublishedEvent>();

        var watching = Task.Run(async () =>
        {
            await foreach (var next in hub.WatchAsync(runId))
            {
                received.Add(next);

                if (received.Count == 2)
                {
                    break;
                }
            }
        });

        // Gives the background task a moment to reach its subscription before there is anything
        // for it to see — the same style of wait RunCoordinatorTests already uses for its own
        // background task.
        await Task.Delay(100);

        hub.Publish(runId, 2, RunStepName.Change, new AgentSaid("live one"));
        hub.Publish(runId, 2, RunStepName.Change, new AgentSaid("live two"));

        await watching.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["live one", "live two"], received.Select(Text));
    }

    [Fact]
    public async Task Closing_a_run_ends_a_watcher_that_is_waiting_on_the_next_event()
    {
        var hub = new RunEventHub();
        const string runId = "cccccccc";

        var watching = Task.Run(async () =>
        {
            var count = 0;

            await foreach (var _ in hub.WatchAsync(runId))
            {
                count++;
            }

            return count;
        });

        await Task.Delay(100);

        hub.Close(runId);

        // If Close did not reach an already-waiting watcher, this would hang rather than fail.
        var count = await watching.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, count);
    }

    [Fact]
    public async Task A_watcher_that_stops_reading_is_dropped_rather_than_stalling_the_publisher()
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

            hub.Publish(runId, 1, RunStepName.Understand, new AgentSaid("first"));

            Assert.True(await registering.WaitAsync(TimeSpan.FromSeconds(5)));

            var publishing = Task.Run(() =>
            {
                for (var i = 0; i < 10_000; i++)
                {
                    hub.Publish(runId, 1, RunStepName.Understand, new AgentSaid($"line {i}"));
                }
            });

            await publishing.WaitAsync(TimeSpan.FromSeconds(5));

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

            var total = await drainTask.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(
                total < 10_001,
                $"expected the watcher to be cut off well short of everything published, got {total}");
        }
        finally
        {
            await enumerator.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_run_that_never_published_anything_still_ends_a_watcher_once_closed()
    {
        // Covers a run that fails before an agent step ever runs — prepare, say. Nothing was ever
        // published, but a browser asking to watch it must still be told there is nothing coming
        // rather than left waiting on a stream that was never opened.
        var hub = new RunEventHub();
        const string runId = "eeeeeeee";

        hub.Close(runId);

        var replayed = new List<RunPublishedEvent>();

        await foreach (var next in hub.WatchAsync(runId).WithCancellation(
            new CancellationTokenSource(TimeSpan.FromSeconds(5)).Token))
        {
            replayed.Add(next);
        }

        Assert.Empty(replayed);
    }

    private static string Text(RunPublishedEvent published) => Assert.IsType<AgentSaid>(published.Event).Text;
}
