using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Builders;

/// <summary>A real chat store over a throwaway folder, with chats put into it as the tool would.</summary>
internal sealed class StoredChats : IDisposable
{
    private static readonly DateTimeOffset When = new(2026, 12, 11, 22, 15, 30, TimeSpan.Zero);

    private readonly TempFolder _folder = new();

    public StoredChats()
    {
        Time = new FakeTimeProvider(When);
        Store = NewStore();
    }

    public ChatFileStore Store { get; }

    public FakeTimeProvider Time { get; }

    /// <summary>The folder the store keeps the chat files under, for a test that reaches into it.</summary>
    public string Root => Path.Combine(_folder.Path, "chats");

    /// <summary>Starts a chat with the usual agent and model, and moves the clock on.</summary>
    public string Start(ChatPlace place)
    {
        var chat = Store.Start(place, "claude", "sonnet");

        Time.Advance(TimeSpan.FromMinutes(1));

        return chat.Id;
    }

    /// <summary>Adds the person's words, and a reply when the answer is given.</summary>
    public void Exchange(
        string chatId,
        string person,
        string? answer = null,
        ChatReplyOutcome outcome = ChatReplyOutcome.Answered)
    {
        Store.AddPersonMessage(chatId, person);

        if (answer is not null)
        {
            var reply = Store.BeginReply(chatId)
                ?? throw new InvalidOperationException("The chat has no room for a reply.");

            Store.EndReply(
                chatId,
                reply.Number,
                new ChatReplyEnding { Outcome = outcome, Text = answer });
        }

        Time.Advance(TimeSpan.FromMinutes(1));
    }

    /// <summary>A second store over the same folder, as a later run of the tool would open it.</summary>
    public ChatFileStore Reopen() => NewStore();

    public void Dispose() => _folder.Dispose();

    private ChatFileStore NewStore() =>
        new(Root, NullLogger<ChatFileStore>.Instance, Time);
}
