using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.ChatTurns;

public sealed class ChatLiveHubTests
{
    [Fact]
    public async Task WatchAsync_NoTurnRunning_EndsAtOnce()
    {
        var hub = new ChatLiveHub(TimeProvider.System);
        var seen = new List<ChatLiveEvent>();

        using var stop = new CancellationTokenSource(TestWaits.StuckAfter);

        await foreach (var @event in hub.WatchAsync("chat", stop.Token))
        {
            seen.Add(@event);
        }

        seen.ShouldBeEmpty();
    }

    [Fact]
    public async Task WatchAsync_LateWatcher_ReplaysTheRunningTurnInOrder()
    {
        var hub = new ChatLiveHub(TimeProvider.System);
        var turn = hub.Begin("chat", 4);

        turn.Said("one");
        turn.Said("two");

        var enumerator = hub.WatchAsync("chat").GetAsyncEnumerator();

        try
        {
            var seen = await Read(enumerator, 3);

            seen.Select(item => item.Kind).ShouldBe(
                [ChatLiveKind.Began, ChatLiveKind.Said, ChatLiveKind.Said]);
            seen.Select(item => item.Sequence).ShouldBe([1, 2, 3]);
            seen.Where(item => item.Kind == ChatLiveKind.Said).Select(item => item.Text)
                .ShouldBe(["one", "two"]);

            turn.End(ChatReplyOutcome.Answered);
        }
        finally
        {
            await Disposed(enumerator);
        }
    }

    [Fact]
    public async Task WatchAsync_PublishedWhileWatching_ReceivesEvents()
    {
        var hub = new ChatLiveHub(TimeProvider.System);
        var turn = hub.Begin("chat", 1);
        var enumerator = hub.WatchAsync("chat").GetAsyncEnumerator();

        try
        {
            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeTrue();
            enumerator.Current.Kind.ShouldBe(ChatLiveKind.Began);

            turn.Said("live");

            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeTrue();
            enumerator.Current.Kind.ShouldBe(ChatLiveKind.Said);
            enumerator.Current.Text.ShouldBe("live");

            turn.End(ChatReplyOutcome.Answered);

            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeTrue();
            enumerator.Current.Kind.ShouldBe(ChatLiveKind.Ended);
            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeFalse();
        }
        finally
        {
            await Disposed(enumerator);
        }
    }

    [Fact]
    public async Task WatchAsync_TurnEnds_EndsTheWatch()
    {
        var hub = new ChatLiveHub(TimeProvider.System);
        var turn = hub.Begin("chat", 1);
        var enumerator = hub.WatchAsync("chat").GetAsyncEnumerator();

        try
        {
            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeTrue();

            turn.End(ChatReplyOutcome.Failed);

            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeTrue();
            enumerator.Current.Kind.ShouldBe(ChatLiveKind.Ended);
            enumerator.Current.Outcome.ShouldBe(ChatReplyOutcome.Failed);
            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeFalse();
        }
        finally
        {
            await Disposed(enumerator);
        }
    }

    [Fact]
    public async Task WatchAsync_NextTurnOfTheSameChat_StartsFromNothing()
    {
        var hub = new ChatLiveHub(TimeProvider.System);
        var first = hub.Begin("chat", 1);

        first.Said("old");
        first.End(ChatReplyOutcome.Answered);

        var second = hub.Begin("chat", 2);

        second.Said("new");

        var enumerator = hub.WatchAsync("chat").GetAsyncEnumerator();

        try
        {
            var seen = await Read(enumerator, 2);

            seen.Select(item => item.Kind).ShouldBe([ChatLiveKind.Began, ChatLiveKind.Said]);
            seen.Select(item => item.Sequence).ShouldBe([1, 2]);
            seen.Select(item => item.Reply).ShouldBe([2, 2]);
            seen.Select(item => item.Text).ShouldBe([null, "new"]);

            second.End(ChatReplyOutcome.Answered);
        }
        finally
        {
            await Disposed(enumerator);
        }
    }

    [Fact]
    public async Task WatchAsync_WatcherStopsReading_DropsWatcher()
    {
        var hub = new ChatLiveHub(TimeProvider.System);
        var turn = hub.Begin("chat", 1);
        var enumerator = hub.WatchAsync("chat").GetAsyncEnumerator();

        try
        {
            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeTrue();

            var publishing = Task.Run(() =>
            {
                for (var line = 0; line < 10_000; line++)
                {
                    turn.Said($"line {line}");
                }
            });

            await publishing.WaitAsync(TestWaits.StuckAfter);

            var drain = Task.Run(async () =>
            {
                var count = 1;

                while (await enumerator.MoveNextAsync())
                {
                    count++;
                }

                return count;
            });

            var total = await Moved(drain);

            total.ShouldBeLessThan(10_001);
        }
        finally
        {
            await Disposed(enumerator);
        }
    }

    [Fact]
    public async Task WatchAsync_BacklogOverTheLimit_KeepsTheNewestSaidText()
    {
        var hub = new ChatLiveHub(TimeProvider.System);
        var turn = hub.Begin("chat", 1);

        turn.Said(new string('a', ChatLiveHub.BacklogLimit / 2));
        turn.Said(new string('b', ChatLiveHub.BacklogLimit / 2));
        turn.Said(new string('c', ChatLiveHub.BacklogLimit / 2));

        var enumerator = hub.WatchAsync("chat").GetAsyncEnumerator();

        try
        {
            var seen = await Read(enumerator, 3);

            seen.Select(item => item.Kind).ShouldBe(
                [ChatLiveKind.Began, ChatLiveKind.Said, ChatLiveKind.Said]);
            seen.Select(item => item.Sequence).ShouldBe([1, 3, 4]);
            seen.Skip(1).Select(item => item.Text![0]).ShouldBe(['b', 'c']);

            turn.End(ChatReplyOutcome.Answered);
        }
        finally
        {
            await Disposed(enumerator);
        }
    }

    [Fact]
    public async Task WatchAsync_TwoChats_EachSeesOnlyItsOwn()
    {
        var hub = new ChatLiveHub(TimeProvider.System);
        var first = hub.Begin("first", 1);
        var second = hub.Begin("second", 1);

        first.Said("one");
        second.Said("two");

        var firstWatcher = hub.WatchAsync("first").GetAsyncEnumerator();
        var secondWatcher = hub.WatchAsync("second").GetAsyncEnumerator();

        try
        {
            var seenFirst = await Read(firstWatcher, 2);
            var seenSecond = await Read(secondWatcher, 2);

            seenFirst.Select(item => item.Text).ShouldBe([null, "one"]);
            seenSecond.Select(item => item.Text).ShouldBe([null, "two"]);

            first.End(ChatReplyOutcome.Answered);
            second.End(ChatReplyOutcome.Answered);
        }
        finally
        {
            await Disposed(firstWatcher);
            await Disposed(secondWatcher);
        }
    }

    [Fact]
    public async Task WatchAsync_Always_StampsEventsFromTheHubsClockAndCountsFromOne()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero));
        var hub = new ChatLiveHub(time);
        var turn = hub.Begin("chat", 9);
        var beganAt = time.GetUtcNow();

        time.Advance(TimeSpan.FromSeconds(1));
        turn.Said("hello");
        var saidAt = time.GetUtcNow();

        time.Advance(TimeSpan.FromSeconds(1));
        turn.CommandCalled("echo", ChatCommandResult.Refused);
        var calledAt = time.GetUtcNow();

        var enumerator = hub.WatchAsync("chat").GetAsyncEnumerator();

        try
        {
            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeTrue();
            var began = enumerator.Current;

            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeTrue();
            var said = enumerator.Current;

            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeTrue();
            var called = enumerator.Current;

            time.Advance(TimeSpan.FromSeconds(1));
            turn.End(ChatReplyOutcome.Failed);
            var endedAt = time.GetUtcNow();

            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeTrue();
            var ended = enumerator.Current;

            new[] { began, said, called, ended }.Select(item => item.Sequence).ShouldBe([1, 2, 3, 4]);
            new[] { began, said, called, ended }.Select(item => item.At)
                .ShouldBe([beganAt, saidAt, calledAt, endedAt]);
            new[] { began, said, called, ended }.Select(item => item.Reply).ShouldBe([9, 9, 9, 9]);

            began.Text.ShouldBeNull();
            began.Command.ShouldBeNull();
            began.Result.ShouldBeNull();
            began.Outcome.ShouldBeNull();

            said.Text.ShouldBe("hello");
            said.Command.ShouldBeNull();
            said.Result.ShouldBeNull();
            said.Outcome.ShouldBeNull();

            called.Text.ShouldBeNull();
            called.Command.ShouldBe("echo");
            called.Result.ShouldBe(ChatCommandResult.Refused);
            called.Outcome.ShouldBeNull();

            ended.Text.ShouldBeNull();
            ended.Command.ShouldBeNull();
            ended.Result.ShouldBeNull();
            ended.Outcome.ShouldBe(ChatReplyOutcome.Failed);
        }
        finally
        {
            await Disposed(enumerator);
        }
    }

    [Fact]
    public void Begin_TurnAlreadyRunningForTheChat_Throws()
    {
        var hub = new ChatLiveHub(TimeProvider.System);
        var turn = hub.Begin("chat", 1);

        Should.Throw<InvalidOperationException>(() => hub.Begin("chat", 2));

        turn.End(ChatReplyOutcome.Answered);
    }

    [Fact]
    public async Task Begin_OldTurnEndsAfterANewTurnBegan_DoesNotEndTheNewOne()
    {
        var hub = new ChatLiveHub(TimeProvider.System);
        var old = hub.Begin("chat", 1);

        old.Said("old");
        old.End(ChatReplyOutcome.Answered);

        var current = hub.Begin("chat", 2);

        current.Said("new");

        old.End(ChatReplyOutcome.Failed);
        old.Said("late");
        old.CommandCalled("echo", ChatCommandResult.Answered);

        var enumerator = hub.WatchAsync("chat").GetAsyncEnumerator();

        try
        {
            var seen = await Read(enumerator, 2);

            current.End(ChatReplyOutcome.Stopped);

            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeTrue();
            seen.Add(enumerator.Current);

            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeFalse();

            seen.Select(item => item.Kind).ShouldBe(
                [ChatLiveKind.Began, ChatLiveKind.Said, ChatLiveKind.Ended]);
            seen.Select(item => item.Sequence).ShouldBe([1, 2, 3]);
            seen.Select(item => item.Text).ShouldBe([null, "new", null]);
            seen.ShouldNotContain(item => item.Kind == ChatLiveKind.CommandCalled);
        }
        finally
        {
            await Disposed(enumerator);
        }
    }

    private static async Task<List<ChatLiveEvent>> Read(
        IAsyncEnumerator<ChatLiveEvent> enumerator,
        int count)
    {
        var seen = new List<ChatLiveEvent>();

        for (var at = 0; at < count; at++)
        {
            (await Moved(enumerator.MoveNextAsync().AsTask())).ShouldBeTrue();
            seen.Add(enumerator.Current);
        }

        return seen;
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
                $"The watcher was stuck: the chat live hub did not reach it within {TestWaits.StuckAfter.TotalMinutes} minutes.");
        }
    }

    private static async Task Disposed(IAsyncEnumerator<ChatLiveEvent> enumerator)
    {
        try
        {
            await enumerator.DisposeAsync();
        }
        catch (NotSupportedException)
        {
            // TestState arrives only after the test has finished, too late for this tidy-up.
        }
    }
}
