using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;
using KnowledgeNetworkCode.Orchestration.Commands;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Commands;

public sealed class WhatWasSaidInThisChatTests : IDisposable
{
    private static readonly ChatPlace Card12 = ChatPlaces.Card("acme/one", 12);

    private static readonly Caller BoardChat =
        new("chat-one", "Chat one", CallerKind.Chat, ChatPlaces.BoardKind);

    private readonly StoredChats _chats = new();

    public void Dispose() => _chats.Dispose();

    [Fact]
    public async Task RunAsync_CardChat_GivesItsMessagesWholeAndInOrderWithPlaceSpeakerAndTimes()
    {
        var id = _chats.Start(Card12);
        var person = "He said \"hello\".\nsecond line <tag> " + new string('x', 5000);
        _chats.Exchange(id, person, "Two reviews are open.");
        var stored = _chats.Store.Read(id)!;

        var said = (await RunAsync(id)).Facts.ShouldBeOfType<ChatSaid>();

        said.Chat.ShouldBe(id);
        said.Kind.ShouldBe(ChatPlaces.CardKind);
        said.Key.ShouldBe("acme/one/12");
        said.Repository.ShouldBe("acme/one");
        said.Number.ShouldBe(12);
        said.Board.ShouldBeNull();
        said.StartedAt.ShouldBe(stored.StartedAt);
        said.LastUsedAt.ShouldBe(stored.LastUsedAt);
        said.IsCurrent.ShouldBeTrue();
        said.MessageCount.ShouldBe(2);
        said.From.ShouldBe(1);
        said.Next.ShouldBeNull();
        said.Messages.Count.ShouldBe(2);

        var question = said.Messages[0];

        question.Number.ShouldBe(1);
        question.Speaker.ShouldBe(ChatSpeaker.Person);
        question.At.ShouldBe(stored.Messages[0].SaidAt);
        question.Text.ShouldBe(person);
        question.Reply.ShouldBeNull();
        question.EndedAt.ShouldBeNull();

        var answer = said.Messages[1];

        answer.Number.ShouldBe(2);
        answer.Speaker.ShouldBe(ChatSpeaker.Ai);
        answer.At.ShouldBe(stored.Messages[1].SaidAt);
        answer.Text.ShouldBe("Two reviews are open.");
        answer.Reply.ShouldBe(ChatReplyState.Answered);
        answer.EndedAt.ShouldBe(stored.Messages[1].EndedAt);
    }

    [Fact]
    public async Task RunAsync_SetAsideChat_ReadsWithIsCurrentFalse()
    {
        var earlier = _chats.Start(Card12);
        _chats.Exchange(earlier, "the earlier question", "the earlier answer");
        var later = _chats.Start(Card12);
        _chats.Exchange(later, "the later question", "the later answer");

        var said = (await RunAsync(earlier)).Facts.ShouldBeOfType<ChatSaid>();

        said.IsCurrent.ShouldBeFalse();
        said.Messages.Select(message => message.Text)
            .ShouldBe(new[] { "the earlier question", "the earlier answer" });
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("stopped")]
    [InlineData("writing")]
    [InlineData("reopened")]
    public async Task RunAsync_ReplyThatDidNotAnswer_ShowsItsStateAndTheWordsSoFar(string kind)
    {
        var id = _chats.Start(Card12);
        _chats.Store.AddPersonMessage(id, "a question");
        var reply = _chats.Store.BeginReply(id)!;

        if (kind is "failed" or "stopped")
        {
            _chats.Store.EndReply(id, reply.Number, new ChatReplyEnding
            {
                Outcome = kind == "failed" ? ChatReplyOutcome.Failed : ChatReplyOutcome.Stopped,
                Text = kind == "failed" ? "It failed." : "half an answer",
            });
        }

        _chats.Time.Advance(TimeSpan.FromMinutes(1));

        var store = kind == "reopened" ? (IChatStore)_chats.Reopen() : _chats.Store;
        var said = (await RunAsync(store, id)).Facts.ShouldBeOfType<ChatSaid>();
        var replyMessage = said.Messages.Single(message => message.Speaker == ChatSpeaker.Ai);

        switch (kind)
        {
            case "failed":
                replyMessage.Reply.ShouldBe(ChatReplyState.Failed);
                replyMessage.Text.ShouldBe("It failed.");
                replyMessage.EndedAt.ShouldNotBeNull();
                break;
            case "stopped":
                replyMessage.Reply.ShouldBe(ChatReplyState.Stopped);
                replyMessage.Text.ShouldBe("half an answer");
                replyMessage.EndedAt.ShouldNotBeNull();
                break;
            case "writing":
                replyMessage.Reply.ShouldBe(ChatReplyState.Writing);
                replyMessage.Text.ShouldBe("");
                replyMessage.EndedAt.ShouldBeNull();
                break;
            default:
                replyMessage.Reply.ShouldBe(ChatReplyState.NeverAnswered);
                replyMessage.Text.ShouldBe("");
                replyMessage.EndedAt.ShouldBeNull();
                break;
        }
    }

    [Fact]
    public async Task RunAsync_MoreMessagesThanOneAnswerHolds_PagesWithFromAndNext()
    {
        var id = _chats.Start(Card12);

        for (var number = 1; number <= 120; number++)
        {
            _chats.Exchange(id, $"message {number}");
        }

        var first = (await RunAsync(id)).Facts.ShouldBeOfType<ChatSaid>();

        first.From.ShouldBe(1);
        first.Next.ShouldBe(51);
        first.Messages.Select(message => message.Number)
            .ShouldBe(Enumerable.Range(1, 50));

        var second = (await RunAsync(id, "51")).Facts.ShouldBeOfType<ChatSaid>();

        second.From.ShouldBe(51);
        second.Next.ShouldBe(101);
        second.Messages.Select(message => message.Number)
            .ShouldBe(Enumerable.Range(51, 50));

        var third = (await RunAsync(id, "101")).Facts.ShouldBeOfType<ChatSaid>();

        third.From.ShouldBe(101);
        third.Next.ShouldBeNull();
        third.Messages.Select(message => message.Number)
            .ShouldBe(Enumerable.Range(101, 20));
    }

    [Theory]
    [InlineData(3, "4")]
    [InlineData(0, "2")]
    public async Task RunAsync_FromBeyondTheLastMessage_RefusesAsWrongInputNamingTheLast(
        int messages, string from)
    {
        var id = _chats.Start(Card12);

        for (var number = 1; number <= messages; number++)
        {
            _chats.Exchange(id, $"message {number}");
        }

        var answer = await RunAsync(id, from);

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.WrongInput);

        if (messages > 0)
        {
            answer.Refusal.Sentence.ShouldContain("last message is number 3");
        }
        else
        {
            answer.Refusal.Sentence.ShouldContain("no message yet");
        }
    }

    [Theory]
    [InlineData("00000000")]
    [InlineData("../x")]
    [InlineData("*")]
    [InlineData("deleted")]
    public async Task RunAsync_ChatNotThere_RefusesAsNoSuchThing(string id)
    {
        var missing = id;

        if (id == "deleted")
        {
            missing = _chats.Start(Card12);
            _chats.Exchange(missing, "a question");
            var path = Directory.EnumerateFiles(_chats.Root, "*.jsonl", SearchOption.AllDirectories)
                .Single();
            File.Delete(path);
        }

        var answer = await RunAsync(missing);

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldBe($"There is no chat with the id '{missing}'.");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("1.5")]
    public async Task RunAsync_FromNotAWholeNumberFromOne_RefusesAsWrongInput(string from)
    {
        var id = _chats.Start(Card12);
        _chats.Exchange(id, "a question", "an answer");

        var answer = await RunAsync(id, from);

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.WrongInput);
        answer.Refusal.Sentence.ShouldContain("from");
    }

    [Fact]
    public async Task RunAsync_Always_AnswersNoAgentModelSessionSpendingOrCommandNames()
    {
        var chat = _chats.Store.Start(Card12, "agent-ZEBRA", "model-QUOKKA");
        _chats.Store.AddPersonMessage(chat.Id, "a question");
        var reply = _chats.Store.BeginReply(chat.Id)!;
        _chats.Store.EndReply(chat.Id, reply.Number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "an answer",
            Usage = new AgentUsage(1, 2, null, null, null, null),
            SizeInDollars = 12.3456m,
            Commands = [new ChatCommandUse("marker_command", ChatCommandResult.Answered)],
        });
        _chats.Store.SetSession(chat.Id, "ses-WOMBAT");
        _chats.Time.Advance(TimeSpan.FromMinutes(1));

        var answer = await RunAsync(chat.Id);
        var written = answer.Json();

        written.ShouldNotContain("agent-ZEBRA");
        written.ShouldNotContain("model-QUOKKA");
        written.ShouldNotContain("ses-WOMBAT");
        written.ShouldNotContain("marker_command");
        written.ShouldNotContain("12.3456");
    }

    [Fact]
    public async Task RunAsync_AnswerOverTheLimit_IsHeldForTheCallingChatAndPagedByMoreOfAHeldResult()
    {
        var id = _chats.Start(Card12);

        for (var number = 0; number < 50; number++)
        {
            _chats.Exchange(id, new string('a', 1000));
        }

        var held = new HeldResults();
        var catalogue = new CommandCatalogue(
            [new WhatWasSaidInThisChat(_chats.Store), new MoreOfAHeldResult(held)],
            NullLogger<CommandCatalogue>.Instance,
            held);
        var answer = await catalogue.RunAsync(
            "what_was_said_in_this_chat",
            new Dictionary<string, string> { ["chat"] = id },
            BoardChat,
            CancellationToken.None);
        var facts = JsonNode.Parse(answer.Json())!["facts"]!;

        facts["held"]!.GetValue<bool>().ShouldBeTrue();

        var handle = facts["handle"]!.GetValue<string>();
        var size = facts["size"]!.GetValue<int>();
        var whole = held.Find(BoardChat.Id, handle);

        whole.ShouldNotBeNull();
        whole!.Length.ShouldBe(size);

        var firstPart = facts["text"]!.GetValue<string>();
        var next = facts["next"]!.GetValue<int>();

        firstPart.ShouldBe(whole[..firstPart.Length]);
        next.ShouldBe(firstPart.Length);

        var more = await catalogue.RunAsync(
            "more_of_a_held_result",
            new Dictionary<string, string>
            {
                ["handle"] = handle,
                ["from"] = next.ToString(),
            },
            BoardChat,
            CancellationToken.None);
        var part = JsonNode.Parse(more.Json())!["facts"]!;
        var partText = part["text"]!.GetValue<string>();

        part["from"]!.GetValue<int>().ShouldBe(next);
        whole.Substring(next, partText.Length).ShouldBe(partText);

        var other = new Caller("chat-two", "Chat two", CallerKind.Chat, ChatPlaces.BoardKind);
        var refused = await catalogue.RunAsync(
            "more_of_a_held_result",
            new Dictionary<string, string> { ["handle"] = handle },
            other,
            CancellationToken.None);

        refused.Facts.ShouldBeNull();
        refused.Refusal.ShouldNotBeNull();
        refused.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        refused.Refusal.Sentence.ShouldContain("no held result");
    }

    private Task<CommandAnswer> RunAsync(string chat, string? from = null) =>
        RunAsync(_chats.Store, chat, from);

    private static Task<CommandAnswer> RunAsync(IChatStore store, string chat, string? from = null)
    {
        var inputs = new Dictionary<string, string> { ["chat"] = chat };

        if (from is not null)
        {
            inputs["from"] = from;
        }

        return new WhatWasSaidInThisChat(store).RunAsync(
            new CommandCall(BoardChat, inputs), CancellationToken.None);
    }
}
