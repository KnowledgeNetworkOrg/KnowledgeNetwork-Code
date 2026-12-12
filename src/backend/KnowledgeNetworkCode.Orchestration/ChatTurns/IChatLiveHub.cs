namespace KnowledgeNetworkCode.Orchestration.ChatTurns;

/// <summary>Holds each chat's running turn for a page to watch, and forgets it when the turn ends.</summary>
public interface IChatLiveHub
{
    /// <summary>Starts a chat's feed and publishes its first event.</summary>
    /// <exception cref="InvalidOperationException">That chat already has a turn running.</exception>
    IChatLiveTurn Begin(string chatId, int reply);

    /// <summary>
    /// Replays the running turn's backlog, then delivers its events as they happen, ending when the
    /// turn ends. With no turn running it ends at once with no events.
    /// </summary>
    IAsyncEnumerable<ChatLiveEvent> WatchAsync(string chatId, CancellationToken cancellationToken = default);
}
