using KnowledgeNetworkCode.Orchestration.Startup;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Startup;

/// <summary>
/// What the page server is saying, handed to whatever is showing it.
/// </summary>
/// <remarks>
/// Worth testing because it replaced something that looked like it worked. The page server's output
/// used to reach the screen through a file, and the bug that arrangement hid was invisible until
/// somebody looked: the file outlives the session, so the pane opened showing every session at
/// once. The tests below are mostly about that — a watcher is caught up on <em>this</em> session,
/// bounded, and never made worse off by being slow.
/// </remarks>
public sealed class PageServerOutputTests
{
    /// <summary>
    /// Long enough that a loaded machine does not fail a test, short enough that a genuine hang is
    /// reported as one rather than waiting for the whole suite's patience to run out.
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task WatchAsync_LinesSaidBefore_ReplaysThenFollows()
    {
        var output = new PageServerOutput();

        output.Publish("VITE ready");
        output.Publish("Local: http://localhost:5173/");

        using var stop = new CancellationTokenSource(Patience);
        var watching = output.WatchAsync(stop.Token).GetAsyncEnumerator(stop.Token);

        (await watching.MoveNextAsync()).ShouldBeTrue();
        watching.Current.ShouldBe("VITE ready");

        (await watching.MoveNextAsync()).ShouldBeTrue();
        watching.Current.ShouldBe("Local: http://localhost:5173/");

        output.Publish("page reloaded");

        (await watching.MoveNextAsync()).ShouldBeTrue();
        watching.Current.ShouldBe("page reloaded");

        await watching.DisposeAsync();
    }

    [Fact]
    public async Task WatchAsync_TwoWatchers_BothSeeEachLine()
    {
        var output = new PageServerOutput();

        using var stop = new CancellationTokenSource(Patience);
        var first = output.WatchAsync(stop.Token).GetAsyncEnumerator(stop.Token);
        var second = output.WatchAsync(stop.Token).GetAsyncEnumerator(stop.Token);

        // Each attaches on its first read, so both are attached before anything is said.
        output.Publish("attached");
        (await first.MoveNextAsync()).ShouldBeTrue();
        (await second.MoveNextAsync()).ShouldBeTrue();

        output.Publish("something happened");

        (await first.MoveNextAsync()).ShouldBeTrue();
        (await second.MoveNextAsync()).ShouldBeTrue();
        first.Current.ShouldBe("something happened");
        second.Current.ShouldBe("something happened");

        await first.DisposeAsync();
        await second.DisposeAsync();
    }

    /// <summary>
    /// The whole point of the change: a watcher is caught up, but on a bounded recent past.
    /// </summary>
    /// <remarks>
    /// A dev server left running all day says a great deal. Replaying every word of it into a pane
    /// that has just opened is the failure this replaced, in a different costume.
    /// </remarks>
    [Fact]
    public async Task WatchAsync_LateWatcher_ReplaysOnlyRecentPast()
    {
        var output = new PageServerOutput();

        for (var i = 1; i <= 5_000; i++)
        {
            output.Publish($"line {i}");
        }

        using var stop = new CancellationTokenSource(Patience);
        var watching = output.WatchAsync(stop.Token).GetAsyncEnumerator(stop.Token);

        (await watching.MoveNextAsync()).ShouldBeTrue();

        var caughtUp = new List<string> { watching.Current };

        // Published after the watcher attached, so it marks the end of the catching-up.
        output.Publish("live from here");

        while (await watching.MoveNextAsync() && watching.Current != "live from here")
        {
            caughtUp.Add(watching.Current);
        }

        caughtUp[^1].ShouldBe("line 5000");
        caughtUp.ShouldNotContain("line 1");
        caughtUp.Count.ShouldBeLessThan(
            5_000,
            $"A late watcher was given {caughtUp.Count} lines of history, which is the whole session.");

        await watching.DisposeAsync();
    }

    /// <summary>
    /// A slow watcher is a terminal pane. Dropping it would close the pane, taking with it
    /// everything it had already shown — so it keeps its place and loses its oldest unread lines.
    /// </summary>
    /// <remarks>
    /// Deliberately the opposite of the run event hub's policy, where a slow watcher is dropped.
    /// The difference is what is on the other end: a browser tab reconnects by itself and re-reads,
    /// and a pane does not come back.
    /// </remarks>
    [Fact]
    public async Task WatchAsync_WatcherStopsReading_DropsOldestLinesNotWatcher()
    {
        var output = new PageServerOutput();

        using var stop = new CancellationTokenSource(Patience);
        var watching = output.WatchAsync(stop.Token).GetAsyncEnumerator(stop.Token);

        output.Publish("attached");
        (await watching.MoveNextAsync()).ShouldBeTrue();

        // Far more than one watcher's queue holds, with nothing reading them.
        for (var i = 1; i <= 5_000; i++)
        {
            output.Publish($"line {i}");
        }

        output.Publish("the newest line");

        var seen = new List<string>();
        while (await watching.MoveNextAsync())
        {
            seen.Add(watching.Current);

            if (watching.Current == "the newest line")
            {
                break;
            }
        }

        // Still attached and still being given lines: nothing disconnected it for being slow.
        seen.ShouldContain("the newest line");

        // And what it lost was the oldest of them, not the newest.
        seen.ShouldNotContain("line 1");

        await watching.DisposeAsync();
    }

    [Fact]
    public void Recent_NothingSaid_ReturnsNull()
    {
        // Quoted into a failure message when the page server will not start. An empty string there
        // would print a heading followed by silence, which reads as output that was lost.
        new PageServerOutput().Recent(40).ShouldBeNull();
    }

    [Fact]
    public void Recent_ThreeLinesSaid_ReturnsLastInOrder()
    {
        var output = new PageServerOutput();

        output.Publish("one");
        output.Publish("two");
        output.Publish("three");

        output.Recent(2).ShouldBe($"two{Environment.NewLine}three");
    }
}
