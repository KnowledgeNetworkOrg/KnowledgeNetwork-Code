using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.ChatTurns;

public sealed partial class ChatCoordinatorTests
{
    private static readonly ChatPlace Card = ChatPlaces.Card("owner/repo", 7);

    private static readonly ChatPlace Board = ChatPlaces.Board("owner", 3);

    private static readonly DateTimeOffset At = new(2026, 5, 1, 10, 0, 0, TimeSpan.Zero);

    private static StoredChat AStoredChat(
        string id = "0000abcd",
        string? session = null,
        string model = "test-model",
        ChatPlace? place = null) =>
        new(id, place ?? Card, "claude", model, session, At, At, null, []);

    private static ChatMessage Person(string text, int number = 1) =>
        new(number, ChatSpeaker.Person, text, At, null, null, null, null, []);

    private static ChatMessage Reply(
        int number = 2,
        string text = "",
        ChatReplyState state = ChatReplyState.Writing) =>
        new(number, ChatSpeaker.Ai, text, At, state, null, null, null, []);

    private static ChatMessage LastReply(StoredChat chat) =>
        chat.Messages.Last(message => message.Speaker == ChatSpeaker.Ai);

    private static async Task<ChatLiveEvent> Next(IAsyncEnumerator<ChatLiveEvent> watcher)
    {
        var moved = await watcher.MoveNextAsync().AsTask().WaitAsync(TestWaits.StuckAfter);

        moved.ShouldBeTrue("the live feed ended before the event the test was waiting for");

        return watcher.Current;
    }

    private static async Task<ChatLiveEvent> UntilEnded(IAsyncEnumerator<ChatLiveEvent> watcher)
    {
        while (true)
        {
            var next = await Next(watcher);

            if (next.Kind == ChatLiveKind.Ended)
            {
                return next;
            }
        }
    }

    private static async Task<List<ChatLiveEvent>> ReadNext(
        IAsyncEnumerator<ChatLiveEvent> watcher,
        int count)
    {
        var seen = new List<ChatLiveEvent>();

        for (var at = 0; at < count; at++)
        {
            seen.Add(await Next(watcher));
        }

        return seen;
    }

    private static async Task UsedUp(IAsyncEnumerator<ChatLiveEvent> watcher)
    {
        while (await watcher.MoveNextAsync().AsTask().WaitAsync(TestWaits.StuckAfter))
        {
        }
    }

    private static async Task Disposed(IAsyncEnumerator<ChatLiveEvent> watcher)
    {
        try
        {
            await watcher.DisposeAsync();
        }
        catch (NotSupportedException)
        {
            // TestState arrives only after the test has finished, too late for this tidy-up.
        }
    }
}
