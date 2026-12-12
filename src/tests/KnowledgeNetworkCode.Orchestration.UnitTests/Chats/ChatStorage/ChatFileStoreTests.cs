using System.Globalization;
using System.Text;
using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Chats.ChatStorage;

public sealed class ChatFileStoreTests : IDisposable
{
    private static readonly DateTimeOffset When = new(2026, 12, 11, 22, 15, 30, TimeSpan.Zero);

    private static readonly ChatPlace Card12 = ChatPlaces.Card("acme/one", 12);

    private static readonly ChatPlace Card13 = ChatPlaces.Card("acme/one", 13);

    private static readonly ChatPlace Board5 = ChatPlaces.Board("acme", 5);

    private readonly TempFolder _folder = new();
    private readonly FakeTimeProvider _time = new(When);
    private readonly RecordingLogger<ChatFileStore> _logger = new();

    public void Dispose() => _folder.Dispose();

    private string Root => Path.Combine(_folder.Path, "chats");

    private ChatFileStore New(TimeProvider? time = null) => new(Root, _logger, time ?? _time);

    [Fact]
    public void Constructor_NoFolderYet_MakesNothingOnDisk()
    {
        var store = New();

        store.FindCurrent(Card12).ShouldBeNull();
        store.List().ShouldBeEmpty();
        store.Read("3fa9c2d1").ShouldBeNull();

        Directory.Exists(Root).ShouldBeFalse();
    }

    [Fact]
    public void Constructor_ChatsOfAnEarlierStart_AreAllThereAndNothingIsChanged()
    {
        var first = New();
        var card = first.Start(Card12, "claude", "sonnet");
        first.AddPersonMessage(card.Id, "What is blocking this card?");
        var reply = first.BeginReply(card.Id)!;
        first.EndReply(
            card.Id,
            reply.Number,
            new ChatReplyEnding { Outcome = ChatReplyOutcome.Answered, Text = "Two reviews are open." });
        first.SetSession(card.Id, "ses_abc123");

        var boardEarlier = first.Start(Board5, "opencode", "big");
        first.AddPersonMessage(boardEarlier.Id, "hello");
        first.SetSession(boardEarlier.Id, "ses_board");
        var boardCurrent = first.Start(Board5, "opencode", "big");

        var before = Files();

        _time.Advance(TimeSpan.FromDays(3650));
        var second = New();

        second.Read(card.Id)!.Messages.Select(message => message.Text)
            .ShouldBe(["What is blocking this card?", "Two reviews are open."]);
        second.Read(card.Id)!.SessionName.ShouldBe("ses_abc123");
        second.Read(boardEarlier.Id)!.IsCurrent.ShouldBeFalse();
        second.Read(boardCurrent.Id)!.IsCurrent.ShouldBeTrue();

        Files().ShouldBe(before);
    }

    [Fact]
    public void Start_PlaceWithNoChat_MakesItsFileInThePlacesFolderAndReturnsACurrentChat()
    {
        var store = New();

        var chat = store.Start(Card12, "claude", "sonnet");

        var path = Path.Combine(PlaceFolder(Card12), ChatFilePaths.FileNameOf(When, chat.Id));
        File.Exists(path).ShouldBeTrue();

        using var json = JsonDocument.Parse(LinesOf(path).ShouldHaveSingleItem());
        var line = json.RootElement;

        line.GetProperty("type").GetString().ShouldBe("started");
        line.GetProperty("place").GetProperty("kind").GetString().ShouldBe("card");
        line.GetProperty("place").GetProperty("key").GetString().ShouldBe("acme/one/12");
        line.GetProperty("agent").GetString().ShouldBe("claude");
        line.GetProperty("model").GetString().ShouldBe("sonnet");

        chat.IsCurrent.ShouldBeTrue();
        chat.Messages.ShouldBeEmpty();
        chat.SessionName.ShouldBeNull();
        chat.StartedAt.ShouldBe(When);
        chat.LastUsedAt.ShouldBe(When);
        store.FindCurrent(Card12)!.Id.ShouldBe(chat.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Start_PlaceAlreadyHasACurrentChat_SetsItAsideAndKeepsItReadable(bool card)
    {
        var store = New();
        var place = card ? Card12 : Board5;
        var earlier = store.Start(place, "a", "m");
        store.AddPersonMessage(earlier.Id, "earlier words");
        var path = FileOf(earlier);
        var before = File.ReadAllBytes(path);

        _time.Advance(TimeSpan.FromMinutes(1));
        var later = store.Start(place, "a", "m");

        File.ReadAllBytes(path).Take(before.Length).ShouldBe(before);
        var lines = LinesOf(path);
        lines.Count.ShouldBe(3);
        JsonDocument.Parse(lines[^1]).RootElement.GetProperty("type").GetString().ShouldBe("setAside");

        var readEarlier = store.Read(earlier.Id)!;
        readEarlier.IsCurrent.ShouldBeFalse();
        readEarlier.Messages.ShouldHaveSingleItem().Text.ShouldBe("earlier words");

        var readLater = store.Read(later.Id)!;
        readLater.IsCurrent.ShouldBeTrue();
        readLater.Messages.ShouldBeEmpty();
        store.FindCurrent(place)!.Id.ShouldBe(later.Id);
    }

    [Fact]
    public void Start_TwoPlaces_EachKeepsItsOwnCurrentChat()
    {
        var store = New();

        var card12 = store.Start(Card12, "a", "m");
        var card13 = store.Start(Card13, "a", "m");
        var board = store.Start(Board5, "a", "m");

        store.FindCurrent(Card12)!.Id.ShouldBe(card12.Id);
        store.FindCurrent(Card13)!.Id.ShouldBe(card13.Id);
        store.FindCurrent(Board5)!.Id.ShouldBe(board.Id);
    }

    [Fact]
    public void Start_NewKindOfPlace_NeedsNoChangeToTheStore()
    {
        var store = New();
        var place = new ChatPlace("run", "ab12cd34", KeepsSessions: false);

        var chat = store.Start(place, "a", "m");

        Directory.Exists(Path.Combine(Root, "run", "ab12cd34")).ShouldBeTrue();
        store.FindCurrent(place)!.Id.ShouldBe(chat.Id);
        store.List(place).ShouldHaveSingleItem().ChatId.ShouldBe(chat.Id);
        store.SetAside(chat.Id).ShouldBeTrue();
        store.FindCurrent(place).ShouldBeNull();
    }

    [Theory]
    [InlineData("", "m")]
    [InlineData(" ", "m")]
    [InlineData("a", "")]
    [InlineData("a", " ")]
    public void Start_AgentOrModelBlank_ThrowsAndWritesNothing(string agent, string model)
    {
        var store = New();

        Should.Throw<ArgumentException>(() => store.Start(Card12, agent, model));

        Directory.Exists(Root).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-60)]
    public void Start_ClockNotAheadOfTheEarlierChat_StillMakesTheNewOneCurrent(int minutes)
    {
        var earlier = New().Start(Card12, "a", "m");

        var store = New(new FakeTimeProvider(When.AddMinutes(minutes)));
        var later = store.Start(Card12, "a", "m");

        var line = LinesOf(FileOf(later)).ShouldHaveSingleItem();
        JsonDocument.Parse(line).RootElement.GetProperty("at").GetString()
            .ShouldBe(Iso(When.AddTicks(1)));

        store.FindCurrent(Card12)!.Id.ShouldBe(later.Id);
        store.Read(earlier.Id)!.IsCurrent.ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FindCurrent_NoCurrentChatAtThePlace_ReturnsNull(bool setAside)
    {
        var store = New();

        if (setAside)
        {
            var chat = store.Start(Card12, "a", "m");
            store.SetAside(chat.Id);
        }

        store.FindCurrent(Card12).ShouldBeNull();
    }

    [Fact]
    public void FindCurrent_TwoChatsClaimToBeCurrent_ReturnsTheOneMadeCurrentLast()
    {
        WriteChat(Card12, "aaaaaaaa", Started(Card12, When));
        WriteChat(Card12, "bbbbbbbb", Started(Card12, When.AddMinutes(1)));
        WriteChat(Card13, "11111111", Started(Card13, When));
        WriteChat(Card13, "22222222", Started(Card13, When));

        var store = New();

        store.FindCurrent(Card12)!.Id.ShouldBe("bbbbbbbb");
        store.Read("aaaaaaaa")!.IsCurrent.ShouldBeFalse();
        store.Read("aaaaaaaa")!.SetAsideAt.ShouldBe(When.AddMinutes(1));

        store.FindCurrent(Card13)!.Id.ShouldBe("22222222");
    }

    [Fact]
    public void SetAside_CurrentChat_AddsALineAndKeepsEverythingReadable()
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");
        store.AddPersonMessage(chat.Id, "words");
        var path = FileOf(chat);
        var before = File.ReadAllBytes(path);

        store.SetAside(chat.Id).ShouldBeTrue();

        File.ReadAllBytes(path).Take(before.Length).ShouldBe(before);
        LinesOf(path).Count.ShouldBe(3);
        store.FindCurrent(Card12).ShouldBeNull();
        store.Read(chat.Id)!.Messages.ShouldHaveSingleItem().Text.ShouldBe("words");
    }

    [Fact]
    public void SetAside_ChatAlreadySetAside_AddsNoLine()
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");
        store.SetAside(chat.Id);
        var path = FileOf(chat);
        var before = File.ReadAllBytes(path);

        store.SetAside(chat.Id).ShouldBeTrue();

        File.ReadAllBytes(path).ShouldBe(before);

        var earlier = store.Start(Card13, "a", "m");
        store.Start(Card13, "a", "m");
        var earlierPath = FileOf(earlier);
        var earlierBefore = File.ReadAllBytes(earlierPath);

        store.SetAside(earlier.Id).ShouldBeTrue();

        File.ReadAllBytes(earlierPath).ShouldBe(earlierBefore);
    }

    [Fact]
    public void SetAside_NoSuchChat_ReturnsFalse()
    {
        New().SetAside("aaaaaaaa").ShouldBeFalse();
    }

    [Fact]
    public void MakeCurrent_SetAsideBoardChat_BecomesCurrentAndSetsTheOtherAside()
    {
        var store = New();
        var earlier = store.Start(Board5, "a", "m");
        store.AddPersonMessage(earlier.Id, "words");
        var later = store.Start(Board5, "a", "m");

        store.MakeCurrent(earlier.Id).ShouldBeTrue();

        var current = store.FindCurrent(Board5)!;
        current.Id.ShouldBe(earlier.Id);
        current.Messages.ShouldHaveSingleItem().Text.ShouldBe("words");
        store.Read(later.Id)!.IsCurrent.ShouldBeFalse();

        LinesOf(FileOf(earlier)).Last().ShouldContain("\"current\"");
        LinesOf(FileOf(later)).Last().ShouldContain("\"setAside\"");
    }

    [Fact]
    public void MakeCurrent_ChatAlreadyCurrent_AddsNoLine()
    {
        var store = New();
        var chat = store.Start(Board5, "a", "m");
        var before = File.ReadAllBytes(FileOf(chat));

        store.MakeCurrent(chat.Id).ShouldBeTrue();

        File.ReadAllBytes(FileOf(chat)).ShouldBe(before);
    }

    [Fact]
    public void MakeCurrent_SetAsideCardChat_ThrowsAndAddsNoLine()
    {
        var store = New();
        var earlier = store.Start(Card12, "a", "m");
        var later = store.Start(Card12, "a", "m");
        var before = File.ReadAllBytes(FileOf(earlier));

        Should.Throw<InvalidOperationException>(() => store.MakeCurrent(earlier.Id));

        File.ReadAllBytes(FileOf(earlier)).ShouldBe(before);
        store.FindCurrent(Card12)!.Id.ShouldBe(later.Id);
    }

    [Fact]
    public void MakeCurrent_NoSuchChat_ReturnsFalse()
    {
        New().MakeCurrent("aaaaaaaa").ShouldBeFalse();
    }

    [Fact]
    public void AddPersonMessage_Always_StoresTheWordsWholeAndNumbersFromOne()
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");
        var text = "  line one\n\tline two <tag> & café 日本語\n" + new string('x', 200_000) + "  ";

        var first = store.AddPersonMessage(chat.Id, text)!;
        first.Number.ShouldBe(1);
        LinesOf(FileOf(chat)).Count.ShouldBe(2);

        var second = store.AddPersonMessage(chat.Id, "second")!;
        var third = store.AddPersonMessage(chat.Id, "third")!;

        second.Number.ShouldBe(2);
        third.Number.ShouldBe(3);

        var stored = store.Read(chat.Id)!;
        stored.Messages[0].Text.ShouldBe(text);
        stored.Messages.Select(message => message.Number).ShouldBe([1, 2, 3]);
        stored.LastUsedAt.ShouldBe(When);

        var other = store.Start(Card13, "a", "m");
        store.AddPersonMessage(other.Id, "other")!.Number.ShouldBe(1);
    }

    [Fact]
    public async Task AddPersonMessage_ManyAtOnce_NumbersEachOnceAndKeepsEveryLineWhole()
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");
        var calls = Enumerable.Range(0, 20)
            .Select(number => Task.Run(() => store.AddPersonMessage(chat.Id, $"{number} {new string('y', 50_000)}")))
            .ToArray();

        var added = await Task.WhenAll(calls);

        added.Select(message => message!.Number).OrderBy(number => number).ShouldBe(Enumerable.Range(1, 20));
        foreach (var line in LinesOf(FileOf(chat)))
        {
            using var json = JsonDocument.Parse(line);
            json.RootElement.ValueKind.ShouldBe(JsonValueKind.Object);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n")]
    [InlineData(null)]
    public void AddPersonMessage_TextBlank_ThrowsAndAddsNoLine(string? text)
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");
        var before = File.ReadAllBytes(FileOf(chat));

        Should.Throw<ArgumentException>(() => store.AddPersonMessage(chat.Id, text!));

        File.ReadAllBytes(FileOf(chat)).ShouldBe(before);
    }

    [Fact]
    public void AddPersonMessage_ChatSetAside_ThrowsAndAddsNoLine()
    {
        var store = New();
        var earlier = store.Start(Card12, "a", "m");
        store.Start(Card12, "a", "m");
        var before = File.ReadAllBytes(FileOf(earlier));

        Should.Throw<InvalidOperationException>(() => store.AddPersonMessage(earlier.Id, "late words"));

        File.ReadAllBytes(FileOf(earlier)).ShouldBe(before);
    }

    [Theory]
    [InlineData("aaaaaaaa")]
    [InlineData("../x")]
    [InlineData("*")]
    [InlineData(null)]
    public void AddPersonMessage_NoSuchChat_ReturnsNull(string? id)
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");

        if (id is null)
        {
            File.Delete(FileOf(chat));
            id = chat.Id;
        }

        store.AddPersonMessage(id, "words").ShouldBeNull();
    }

    [Fact]
    public void AddPersonMessage_FileEndsInACutOffLine_StartsTheNewLineOnItsOwn()
    {
        var path = WriteChat(Card12, "aaaaaaaa", Started(Card12, When), Person(When, 1, "first"));
        var fragment = "{\"type\":\"person\",\"at\":\"" + Iso(When) + "\",\"n\":2,\"text\":\"half";
        File.AppendAllText(path, fragment);
        var before = File.ReadAllBytes(path);

        var store = New();
        var added = store.AddPersonMessage("aaaaaaaa", "new words")!;

        added.Number.ShouldBe(2);
        File.ReadAllBytes(path).Take(before.Length).ShouldBe(before);
        File.ReadAllText(path).ShouldContain(fragment, Case.Sensitive);
        store.Read("aaaaaaaa")!.Messages.Select(message => message.Text).ShouldBe(["first", "new words"]);
    }

    [Fact]
    public void BeginReply_Always_AddsALineAndTheReplyIsWritingNow()
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");

        var reply = store.BeginReply(chat.Id)!;

        reply.Speaker.ShouldBe(ChatSpeaker.Ai);
        reply.Text.ShouldBe("");
        reply.ReplyState.ShouldBe(ChatReplyState.Writing);
        reply.EndedAt.ShouldBeNull();
        reply.Usage.ShouldBeNull();
        reply.SizeInDollars.ShouldBeNull();
        reply.Commands.ShouldBeEmpty();
        LinesOf(FileOf(chat)).Count.ShouldBe(2);
        LinesOf(FileOf(chat))[^1].ShouldContain("\"replyBegan\"");
    }

    [Fact]
    public void BeginReply_AReplyIsStillWriting_ThrowsAndAddsNoLine()
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");
        store.BeginReply(chat.Id);
        var before = File.ReadAllBytes(FileOf(chat));

        Should.Throw<InvalidOperationException>(() => store.BeginReply(chat.Id));

        File.ReadAllBytes(FileOf(chat)).ShouldBe(before);
    }

    [Fact]
    public void BeginReply_ChatSetAside_ThrowsAndAddsNoLine()
    {
        var store = New();
        var earlier = store.Start(Card12, "a", "m");
        store.Start(Card12, "a", "m");
        var before = File.ReadAllBytes(FileOf(earlier));

        Should.Throw<InvalidOperationException>(() => store.BeginReply(earlier.Id));

        File.ReadAllBytes(FileOf(earlier)).ShouldBe(before);
    }

    [Fact]
    public void BeginReply_NoSuchChat_ReturnsNull()
    {
        New().BeginReply("aaaaaaaa").ShouldBeNull();
    }

    [Fact]
    public void EndReply_Answered_StoresTheWordsTheEndTheSpendingAndTheCommandsInOrder()
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");
        store.AddPersonMessage(chat.Id, "the question");
        var reply = store.BeginReply(chat.Id)!;

        var ended = store.EndReply(chat.Id, reply.Number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "the answer",
            Usage = new AgentUsage(1200, 300, 900, 0, 12, TimeSpan.FromMilliseconds(4200)),
            SizeInDollars = 0.0123m,
            Commands =
            [
                new ChatCommandUse("what_does_this_card_say", ChatCommandResult.Answered),
                new ChatCommandUse("how_is_the_board_going", ChatCommandResult.Refused),
                new ChatCommandUse("why_is_this_run_waiting", ChatCommandResult.Answered),
            ],
        });

        ended.ShouldBeTrue();

        var stored = store.Read(chat.Id)!;
        var answer = stored.Messages.Single(message => message.Speaker == ChatSpeaker.Ai);

        answer.ReplyState.ShouldBe(ChatReplyState.Answered);
        answer.Text.ShouldBe("the answer");
        answer.EndedAt.ShouldBe(When);
        answer.Usage.ShouldBe(new AgentUsage(1200, 300, 900, 0, 12, TimeSpan.FromMilliseconds(4200)));
        answer.Usage!.CacheReadTokens.ShouldBe(900);
        answer.Usage.ModelTime.ShouldBe(TimeSpan.FromMilliseconds(4200));
        answer.SizeInDollars.ShouldBe(0.0123m);
        answer.Commands.ShouldBe([
            new ChatCommandUse("what_does_this_card_say", ChatCommandResult.Answered),
            new ChatCommandUse("how_is_the_board_going", ChatCommandResult.Refused),
            new ChatCommandUse("why_is_this_run_waiting", ChatCommandResult.Answered),
        ]);

        stored.Messages.Single(message => message.Speaker == ChatSpeaker.Person).Text.ShouldBe("the question");
        Should.Throw<InvalidOperationException>(() => store.EndReply(chat.Id, reply.Number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "again",
        }));
    }

    [Theory]
    [InlineData(ChatReplyOutcome.Answered, "done")]
    [InlineData(ChatReplyOutcome.Failed, "it broke")]
    [InlineData(ChatReplyOutcome.Stopped, "what I had so far")]
    public void EndReply_EveryOutcome_ReadsBackAsItself(ChatReplyOutcome outcome, string text)
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");
        var reply = store.BeginReply(chat.Id)!;

        store.EndReply(chat.Id, reply.Number, new ChatReplyEnding { Outcome = outcome, Text = text })
            .ShouldBeTrue();

        var answer = store.Read(chat.Id)!.Messages.Single(message => message.Speaker == ChatSpeaker.Ai);

        answer.ReplyState.ShouldBe(outcome switch
        {
            ChatReplyOutcome.Answered => ChatReplyState.Answered,
            ChatReplyOutcome.Failed => ChatReplyState.Failed,
            _ => ChatReplyState.Stopped,
        });
        answer.Text.ShouldBe(text);
    }

    [Fact]
    public void EndReply_SpendingNotReported_ReadsBackAsNothingNeverZero()
    {
        var store = New();

        var plain = store.Start(Card12, "a", "m");
        var plainReply = store.BeginReply(plain.Id)!;
        store.EndReply(plain.Id, plainReply.Number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "no spending",
        });

        var plainAnswer = store.Read(plain.Id)!.Messages.Single(message => message.Speaker == ChatSpeaker.Ai);
        plainAnswer.Usage.ShouldBeNull();
        plainAnswer.SizeInDollars.ShouldBeNull();
        LinesOf(FileOf(plain))[^1].ShouldNotContain("\"usage\"");
        LinesOf(FileOf(plain))[^1].ShouldNotContain("\"sizeInDollars\"");

        var partial = store.Start(Card13, "a", "m");
        var partialReply = store.BeginReply(partial.Id)!;
        store.EndReply(partial.Id, partialReply.Number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "some spending",
            Usage = new AgentUsage(10, null, null, null, null, null),
        });

        var partialAnswer = store.Read(partial.Id)!.Messages.Single(message => message.Speaker == ChatSpeaker.Ai);
        partialAnswer.Usage!.InputTokens.ShouldBe(10);
        partialAnswer.Usage.OutputTokens.ShouldBeNull();
        partialAnswer.Usage.CacheReadTokens.ShouldBeNull();
        partialAnswer.Usage.ModelTime.ShouldBeNull();
        var line = LinesOf(FileOf(partial))[^1];
        line.ShouldContain("\"inputTokens\":10");
        line.ShouldNotContain("\"outputTokens\"");
        line.ShouldNotContain("\"modelMs\"");
    }

    [Fact]
    public void EndReply_ChatSetAsideWhileWriting_StillEndsIntoThatChat()
    {
        var store = New();
        var earlier = store.Start(Card12, "a", "m");
        var reply = store.BeginReply(earlier.Id)!;
        var later = store.Start(Card12, "a", "m");

        store.EndReply(earlier.Id, reply.Number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "finished anyway",
        }).ShouldBeTrue();

        store.Read(earlier.Id)!.Messages.Single(message => message.Speaker == ChatSpeaker.Ai)
            .Text.ShouldBe("finished anyway");
        store.Read(later.Id)!.Messages.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("person")]
    [InlineData("ended")]
    [InlineData("earlier")]
    public void EndReply_ReplyNotBeingWritten_ThrowsAndAddsNoLine(string kind)
    {
        var chatId = "";
        var number = 0;
        ChatFileStore store;

        switch (kind)
        {
            case "person":
                store = New();
                var personChat = store.Start(Card12, "a", "m");
                store.AddPersonMessage(personChat.Id, "words");
                chatId = personChat.Id;
                number = 1;
                break;
            case "ended":
                store = New();
                var endedChat = store.Start(Card12, "a", "m");
                var endedReply = store.BeginReply(endedChat.Id)!;
                store.EndReply(endedChat.Id, endedReply.Number, new ChatReplyEnding
                {
                    Outcome = ChatReplyOutcome.Answered,
                    Text = "done",
                });
                chatId = endedChat.Id;
                number = endedReply.Number;
                break;
            default:
                var first = New();
                var earlier = first.Start(Card12, "a", "m");
                var earlierReply = first.BeginReply(earlier.Id)!;
                chatId = earlier.Id;
                number = earlierReply.Number;
                store = New();
                break;
        }

        var path = FindFileOf(chatId);
        var before = File.ReadAllBytes(path);

        Should.Throw<InvalidOperationException>(() => store.EndReply(chatId, number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "again",
        }));

        File.ReadAllBytes(path).ShouldBe(before);
    }

    [Fact]
    public void EndReply_NoSuchMessage_ReturnsFalse()
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");

        store.EndReply(chat.Id, 99, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "nothing",
        }).ShouldBeFalse();
        store.EndReply("aaaaaaaa", 1, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "nothing",
        }).ShouldBeFalse();
    }

    [Fact]
    public void SetSession_NameThenAnother_KeepsTheLatestTrimmedAndNullClearsIt()
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");

        store.SetSession(chat.Id, "  ses_one  ").ShouldBeTrue();
        store.Read(chat.Id)!.SessionName.ShouldBe("ses_one");

        store.SetSession(chat.Id, "ses_two").ShouldBeTrue();
        store.Read(chat.Id)!.SessionName.ShouldBe("ses_two");

        store.SetSession(chat.Id, null).ShouldBeTrue();
        store.Read(chat.Id)!.SessionName.ShouldBeNull();

        store.SetSession(chat.Id, "   ").ShouldBeTrue();
        store.Read(chat.Id)!.SessionName.ShouldBeNull();

        store.SetSession(chat.Id, "ses_kept").ShouldBeTrue();
        New().Read(chat.Id)!.SessionName.ShouldBe("ses_kept");

        var earlier = store.Start(Card12, "a", "m");
        store.SetSession(earlier.Id, "ses_late").ShouldBeTrue();
        store.Read(earlier.Id)!.SessionName.ShouldBe("ses_late");
    }

    [Fact]
    public void SetSession_NoSuchChat_ReturnsFalse()
    {
        New().SetSession("aaaaaaaa", "name").ShouldBeFalse();
    }

    [Fact]
    public void List_ChatsAtSeveralPlaces_ReturnsMostRecentlyUsedFirstWithPlaceDatesCountAndFirstQuestion()
    {
        var store = New();
        var first = store.Start(Card12, "claude", "sonnet");
        store.AddPersonMessage(first.Id, "first question");
        var reply = store.BeginReply(first.Id)!;
        store.EndReply(first.Id, reply.Number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "first answer",
        });

        _time.Advance(TimeSpan.FromMinutes(1));
        var second = store.Start(Board5, "opencode", "big");

        _time.Advance(TimeSpan.FromMinutes(1));
        var third = store.Start(Card12, "claude", "sonnet");

        _time.Advance(TimeSpan.FromMinutes(1));
        store.AddPersonMessage(third.Id, "third question");

        var list = store.List();

        list.Select(chat => chat.ChatId).ShouldBe([third.Id, second.Id, first.Id]);

        list[0].Place.ShouldBe(Card12);
        list[0].Agent.ShouldBe("claude");
        list[0].Model.ShouldBe("sonnet");
        list[0].StartedAt.ShouldBe(When.AddMinutes(2));
        list[0].LastUsedAt.ShouldBe(When.AddMinutes(3));
        list[0].IsCurrent.ShouldBeTrue();
        list[0].MessageCount.ShouldBe(1);
        list[0].FirstQuestion.ShouldBe("third question");

        list[1].Place.ShouldBe(Board5);
        list[1].IsCurrent.ShouldBeTrue();
        list[1].MessageCount.ShouldBe(0);
        list[1].FirstQuestion.ShouldBeNull();

        list[2].Place.ShouldBe(Card12);
        list[2].IsCurrent.ShouldBeFalse();
        list[2].MessageCount.ShouldBe(2);
        list[2].FirstQuestion.ShouldBe("first question");
    }

    [Fact]
    public void List_PlaceGiven_ReturnsThatPlacesChatsOnly()
    {
        WriteChat(Card12, "aaaaaaaa", Started(Card12, When), Person(When, 1, "in the folder"));
        WriteChat(Card13, "bbbbbbbb", Started(Card13, When.AddMinutes(1)), Person(When.AddMinutes(1), 1, "elsewhere"));
        WriteChat(Board5, "cccccccc", Started(Board5, When.AddMinutes(2)));

        var movedFrom = PlaceFolder(Card13);
        var movedTo = PlaceFolder(Card12);
        var moved = Path.Combine(movedFrom, ChatFilePaths.FileNameOf(When, "bbbbbbbb"));
        File.Move(moved, Path.Combine(movedTo, ChatFilePaths.FileNameOf(When, "bbbbbbbb")));

        var boardFrom = PlaceFolder(Board5);
        var boardMoved = Path.Combine(boardFrom, ChatFilePaths.FileNameOf(When, "cccccccc"));
        File.Move(boardMoved, Path.Combine(movedTo, ChatFilePaths.FileNameOf(When, "cccccccc")));

        var store = New();

        store.List(Card12).Select(chat => chat.ChatId).ShouldBe(["aaaaaaaa"]);
        store.List(Card13).ShouldBeEmpty();
        store.List(Board5).ShouldBeEmpty();

        var listed = store.List().Single(chat => chat.ChatId == "bbbbbbbb");
        listed.Place.ShouldBe(Card13);
        listed.IsCurrent.ShouldBeFalse();
        store.Read("bbbbbbbb")!.IsCurrent.ShouldBeFalse();

        store.MakeCurrent("cccccccc").ShouldBeFalse();
        store.Read("cccccccc")!.IsCurrent.ShouldBeFalse();
    }

    [Fact]
    public void List_FirstQuestion_IsCutShortAndMissingWhenNoneWasAsked()
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");
        var longQuestion = new string('q', 500);
        store.AddPersonMessage(chat.Id, longQuestion);
        var other = store.Start(Card13, "a", "m");

        store.List(Card12).Single().FirstQuestion.ShouldBe(new string('q', 200) + "…");
        store.Read(chat.Id)!.Messages.ShouldHaveSingleItem().Text.ShouldBe(longQuestion);
        store.List(Card13).Single().ChatId.ShouldBe(other.Id);
        store.List(Card13).Single().FirstQuestion.ShouldBeNull();
    }

    [Fact]
    public void Read_IdInAnotherCase_FindsTheChat()
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");

        store.Read(chat.Id.ToUpperInvariant())!.Id.ShouldBe(chat.Id);
    }

    [Theory]
    [InlineData("aaaaaaaa")]
    [InlineData("../x")]
    [InlineData("*")]
    [InlineData("")]
    public void Read_NoSuchChat_ReturnsNull(string chatId)
    {
        var store = New();
        store.Start(Card12, "a", "m");

        store.Read(chatId).ShouldBeNull();
    }

    [Fact]
    public void Read_FileAddedByHandBetweenCalls_IsFoundByTheNextCall()
    {
        var store = New();
        store.FindCurrent(Card12).ShouldBeNull();

        WriteChat(Card12, "aaaaaaaa", Started(Card12, When), Person(When, 1, "hello"));

        store.FindCurrent(Card12)!.Id.ShouldBe("aaaaaaaa");
        store.List(Card12).ShouldHaveSingleItem().ChatId.ShouldBe("aaaaaaaa");
        store.Read("aaaaaaaa")!.Messages.ShouldHaveSingleItem().Text.ShouldBe("hello");
    }

    [Fact]
    public void Read_FileDeletedByHandBetweenCalls_IsGoneAtTheNextCall()
    {
        WriteChat(Card12, "aaaaaaaa", Started(Card12, When));
        var newer = WriteChat(Card12, "bbbbbbbb", Started(Card12, When.AddMinutes(1)));
        var store = New();
        store.FindCurrent(Card12)!.Id.ShouldBe("bbbbbbbb");

        File.Delete(newer);

        store.Read("bbbbbbbb").ShouldBeNull();
        store.FindCurrent(Card12)!.Id.ShouldBe("aaaaaaaa");
        store.List(Card12).Select(chat => chat.ChatId).ShouldBe(["aaaaaaaa"]);
        File.Exists(newer).ShouldBeFalse();
        Directory.Exists(PlaceFolder(Card12)).ShouldBeTrue();
    }

    [Fact]
    public void Read_ReplyBeganInAnEarlierProcess_IsNeverAnsweredAndNothingIsChanged()
    {
        var first = New();
        var chat = first.Start(Card12, "a", "m");
        first.AddPersonMessage(chat.Id, "before");
        first.BeginReply(chat.Id);
        var path = FileOf(chat);
        var before = File.ReadAllBytes(path);

        var read = New().Read(chat.Id)!;

        var reply = read.Messages.Single(message => message.Speaker == ChatSpeaker.Ai);
        reply.ReplyState.ShouldBe(ChatReplyState.NeverAnswered);
        reply.Text.ShouldBe("");
        reply.EndedAt.ShouldBeNull();
        read.Messages.Single(message => message.Speaker == ChatSpeaker.Person).Text.ShouldBe("before");
        File.ReadAllBytes(path).ShouldBe(before);
    }

    [Fact]
    public void Read_ReplyBeingWrittenNow_IsWritingUntilItEnds()
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");
        var reply = store.BeginReply(chat.Id)!;

        store.Read(chat.Id)!.Messages.Single(message => message.Speaker == ChatSpeaker.Ai)
            .ReplyState.ShouldBe(ChatReplyState.Writing);

        store.EndReply(chat.Id, reply.Number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "done",
        });

        store.Read(chat.Id)!.Messages.Single(message => message.Speaker == ChatSpeaker.Ai)
            .ReplyState.ShouldBe(ChatReplyState.Answered);
    }

    [Fact]
    public void Read_UnknownFieldsOnLines_AreIgnored()
    {
        var started =
            "{\"type\":\"started\",\"at\":\"" + Iso(When) + "\",\"version\":1,\"place\":{\"kind\":\"card\",\"key\":\"acme/one/12\",\"keepsSessions\":false,\"colour\":\"red\"},\"agent\":\"a\",\"model\":\"m\",\"extra\":true}";
        var person = "{\"type\":\"person\",\"at\":\"" + Iso(When) + "\",\"n\":1,\"text\":\"hi\",\"mood\":\"calm\"}";
        var began = "{\"type\":\"replyBegan\",\"at\":\"" + Iso(When) + "\",\"n\":2,\"draft\":true}";
        var ended =
            "{\"type\":\"replyEnded\",\"at\":\"" + Iso(When) + "\",\"reply\":2,\"outcome\":\"answered\",\"text\":\"ok\",\"usage\":{\"inputTokens\":1,\"noise\":9},\"sizeInDollars\":0.5,\"commands\":[{\"command\":\"c\",\"result\":\"answered\",\"args\":{}}],\"other\":1}";
        var session = "{\"type\":\"session\",\"at\":\"" + Iso(When) + "\",\"name\":\"n\",\"extra\":1}";
        var setAside = "{\"type\":\"setAside\",\"at\":\"" + Iso(When) + "\",\"why\":\"tidy\"}";
        var current = "{\"type\":\"current\",\"at\":\"" + Iso(When.AddSeconds(1)) + "\",\"why\":\"back\"}";

        WriteChat(Card12, "aaaaaaaa", started, person, began, ended, session, setAside, current);

        var chat = New().Read("aaaaaaaa")!;

        chat.Messages.Select(message => message.Text).ShouldBe(["hi", "ok"]);
        chat.Messages[1].Usage!.InputTokens.ShouldBe(1);
        chat.Messages[1].SizeInDollars.ShouldBe(0.5m);
        chat.Messages[1].Commands.ShouldHaveSingleItem().Command.ShouldBe("c");
        chat.SessionName.ShouldBe("n");
    }

    [Fact]
    public void Read_UnknownKindOfLine_IsSkippedAndTheRestRead()
    {
        WriteChat(
            Card12,
            "aaaaaaaa",
            Started(Card12, When),
            Person(When, 1, "one"),
            Event("somethingNew", When),
            Person(When.AddSeconds(1), 2, "two"));

        New().Read("aaaaaaaa")!.Messages.Select(message => message.Text).ShouldBe(["one", "two"]);
    }

    [Fact]
    public void Read_OptionalFieldsMissing_ReadAsNothing()
    {
        var started =
            "{\"type\":\"started\",\"at\":\"" + Iso(When) + "\",\"version\":1,\"place\":{\"kind\":\"board\",\"key\":\"acme/5\"}}";
        var began = "{\"type\":\"replyBegan\",\"at\":\"" + Iso(When) + "\",\"n\":1}";
        var ended =
            "{\"type\":\"replyEnded\",\"at\":\"" + Iso(When) + "\",\"reply\":1,\"outcome\":\"failed\"}";
        var beganAgain = "{\"type\":\"replyBegan\",\"at\":\"" + Iso(When.AddSeconds(1)) + "\",\"n\":2}";
        var usageOnly =
            "{\"type\":\"replyEnded\",\"at\":\"" + Iso(When.AddSeconds(2)) + "\",\"reply\":2,\"outcome\":\"answered\",\"usage\":{}}";
        var session = "{\"type\":\"session\",\"at\":\"" + Iso(When) + "\"}";

        WriteChat(Board5, "aaaaaaaa", started, began, ended, beganAgain, usageOnly, session);

        var store = New();
        var chat = store.Read("aaaaaaaa")!;

        chat.Agent.ShouldBe("");
        chat.Model.ShouldBe("");
        chat.SessionName.ShouldBeNull();
        chat.Messages.Count.ShouldBe(2);
        chat.Messages[0].Text.ShouldBe("");
        chat.Messages[0].Usage.ShouldBeNull();
        chat.Messages[0].SizeInDollars.ShouldBeNull();
        chat.Messages[0].Commands.ShouldBeEmpty();
        chat.Messages[1].Usage.ShouldBeNull();
        store.FindCurrent(Board5)!.Id.ShouldBe("aaaaaaaa");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Read_BrokenLastLine_IsIgnored(bool withLineEnd)
    {
        var path = WriteChat(Card12, "aaaaaaaa", Started(Card12, When), Person(When, 1, "first"));
        File.AppendAllText(path, "{\"type\":\"person\",\"at\":\"" + Iso(When) + "\",\"n\":2,\"text\":\"half" + (withLineEnd ? "\n" : ""));

        New().Read("aaaaaaaa")!.Messages.ShouldHaveSingleItem().Text.ShouldBe("first");
    }

    [Fact]
    public void Read_BrokenLineInTheMiddle_IsSkippedAndTheRestRead()
    {
        WriteChat(
            Card12,
            "aaaaaaaa",
            Started(Card12, When),
            "plain text",
            "[\"a\",\"b\"]",
            "",
            Person(When, 1, "kept"));

        New().Read("aaaaaaaa")!.Messages.ShouldHaveSingleItem().Text.ShouldBe("kept");
    }

    public static TheoryData<string> BadLines { get; } = new()
    {
        "{\"type\":\"person\",\"at\":\"" + Iso(When) + "\",\"n\":1}",
        "{\"type\":\"person\",\"at\":\"" + Iso(When) + "\",\"n\":0,\"text\":\"x\"}",
        "{\"type\":\"person\",\"at\":\"" + Iso(When) + "\",\"n\":-1,\"text\":\"x\"}",
        "{\"type\":\"person\",\"at\":\"" + Iso(When) + "\",\"n\":\"x\",\"text\":\"x\"}",
        Person(When, 1, "one") + "\n" + Person(When, 1, "again"),
        "{\"type\":\"replyEnded\",\"at\":\"" + Iso(When) + "\",\"outcome\":\"answered\",\"text\":\"x\"}",
        "{\"type\":\"replyEnded\",\"at\":\"" + Iso(When) + "\",\"reply\":1,\"outcome\":\"answered\",\"text\":\"x\"}",
        ReplyBegan(When, 1) + "\n"
        + "{\"type\":\"replyEnded\",\"at\":\"" + Iso(When) + "\",\"reply\":1,\"outcome\":\"weird\",\"text\":\"x\"}",
        ReplyBegan(When, 1) + "\n"
        + "{\"type\":\"replyEnded\",\"at\":\"" + Iso(When) + "\",\"reply\":1,\"outcome\":\"answered\",\"text\":\"x\"}\n"
        + "{\"type\":\"replyEnded\",\"at\":\"" + Iso(When) + "\",\"reply\":1,\"outcome\":\"failed\",\"text\":\"x\"}",
        "{\"type\":\"person\",\"n\":1,\"text\":\"x\"}",
        "{\"type\":\"person\",\"at\":\"not a time\",\"n\":1,\"text\":\"x\"}",
    };

    [Theory]
    [MemberData(nameof(BadLines))]
    public void Read_LineMissingARequiredField_IsSkipped(string bad)
    {
        WriteChat(Card12, "aaaaaaaa", Started(Card12, When), bad, Person(When.AddSeconds(1), 9, "kept"));

        var chat = New().Read("aaaaaaaa")!;

        chat.Messages[^1].Text.ShouldBe("kept");
        chat.Messages.ShouldNotContain(message => message.Text == "again");
    }

    public static TheoryData<byte[], string?> UnreadableFiles { get; } = new()
    {
        { Encoding.UTF8.GetBytes(""), null },
        { Encoding.UTF8.GetBytes("not a chat"), "not a chat" },
        { Encoding.UTF8.GetBytes(Person(When, 1, "hidden words")), "hidden words" },
        { Encoding.UTF8.GetBytes("{\"type\":\"started\",\"at\":\"" + Iso(When) + "\",\"version\":1,\"place\":{\"kind\":\"Not-A-Kind\",\"key\":\"acme/one/12\"}}"), "Not-A-Kind" },
        { [0xFF, 0xFE, 0x00, 0x80], null },
    };

    [Theory]
    [MemberData(nameof(UnreadableFiles))]
    public void List_FileThatCannotBeUnderstood_IsSkippedNamedByPathAndLeftAlone(byte[] content, string? contentWord)
    {
        var store = New();
        var valid = store.Start(Card13, "a", "m");

        var folder = PlaceFolder(Card12);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, ChatFilePaths.FileNameOf(When, "aaaaaaaa"));
        File.WriteAllBytes(path, content);

        store.List().Select(chat => chat.ChatId).ShouldBe([valid.Id]);
        store.Read("aaaaaaaa").ShouldBeNull();

        File.Exists(path).ShouldBeTrue();
        File.ReadAllBytes(path).ShouldBe(content);

        var warnings = _logger.Entries.Where(entry => entry.Level == LogLevel.Warning).ToList();
        var about = warnings.Where(entry => entry.Message.Contains(path, StringComparison.Ordinal)).ToList();

        about.Count.ShouldBe(1);
        about[0].Message.ShouldContain(path, Case.Sensitive);

        if (contentWord is not null)
        {
            about[0].Message.ShouldNotContain(contentWord, Case.Sensitive);
        }

        store.List();
        _logger.Entries.Count(entry => entry.Message.Contains(path, StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public void List_FileThatIsNotAChatFile_IsIgnoredWithoutALogLine()
    {
        var store = New();
        var chat = store.Start(Card12, "a", "m");
        var folder = PlaceFolder(Card12);
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "a note");
        File.WriteAllText(Path.Combine(folder, "readme.jsonl"), "{}");

        store.List(Card12).ShouldHaveSingleItem().ChatId.ShouldBe(chat.Id);
        _logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void List_FileHeldOpenByAnotherProgram_IsSkippedThisTimeAndFoundNext()
    {
        var path = WriteChat(Card12, "aaaaaaaa", Started(Card12, When));
        var store = New();

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.List(Card12).ShouldBeEmpty();
            _logger.Entries.ShouldContain(entry => entry.Message.Contains(path, StringComparison.Ordinal));
        }

        store.List(Card12).ShouldHaveSingleItem().ChatId.ShouldBe("aaaaaaaa");
    }

    [Fact]
    public void AddPersonMessage_Always_LogsNoWords()
    {
        const string marker = "MARKER-72";
        var store = New();
        var chat = store.Start(Card12, marker, marker);
        store.AddPersonMessage(chat.Id, marker);
        var reply = store.BeginReply(chat.Id)!;
        store.EndReply(chat.Id, reply.Number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = marker,
        });
        store.SetSession(chat.Id, marker);
        store.FindCurrent(Card12);
        store.Read(chat.Id);
        store.List(Card12);
        store.List();
        store.SetAside(chat.Id);

        _logger.Entries.ShouldNotContain(entry => entry.Message.Contains(marker, StringComparison.Ordinal));
    }

    [Fact]
    public void EndReply_Always_LogsNoWordsNamesOrCommands()
    {
        const string marker = "MARKER-73";
        var store = New();
        var chat = store.Start(Board5, "a", "m");
        var reply = store.BeginReply(chat.Id)!;
        store.EndReply(chat.Id, reply.Number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = marker,
            Commands = [new ChatCommandUse(marker, ChatCommandResult.Answered)],
        });
        store.SetSession(chat.Id, marker);
        store.SetAside(chat.Id);
        store.MakeCurrent(chat.Id);
        store.List();
        store.Read(chat.Id);

        _logger.Entries.ShouldNotContain(entry => entry.Message.Contains(marker, StringComparison.Ordinal));
    }

    [Fact]
    public void EndReply_FullChat_WritesEveryLineKindAsDocumented()
    {
        var store = New();
        var chat = store.Start(Board5, "claude", "sonnet");

        _time.Advance(TimeSpan.FromSeconds(11));
        store.AddPersonMessage(chat.Id, "What is blocking this card?");

        _time.Advance(TimeSpan.FromSeconds(1));
        var reply = store.BeginReply(chat.Id)!;

        _time.Advance(TimeSpan.FromSeconds(2));
        store.SetSession(chat.Id, "ses_abc123");

        _time.Advance(TimeSpan.FromSeconds(9));
        store.EndReply(chat.Id, reply.Number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "Two reviews are open.",
            Usage = new AgentUsage(1200, 300, 900, 100, 50, TimeSpan.FromMilliseconds(4200)),
            SizeInDollars = 0.0123m,
            Commands = [new ChatCommandUse("what_does_this_card_say", ChatCommandResult.Answered)],
        });

        store.SetAside(chat.Id);
        _time.Advance(TimeSpan.FromSeconds(1));
        store.MakeCurrent(chat.Id);

        File.ReadAllText(FileOf(chat)).ShouldMatchApproved(builder => builder.NoDiff());
    }

    [Fact]
    public void Start_Always_WritesVersionOneOnTheFirstLineOnly()
    {
        var store = New();
        var chat = store.Start(Board5, "a", "m");
        var path = FileOf(chat);
        var before = File.ReadAllBytes(path);

        LinesOf(path).ShouldHaveSingleItem().ShouldContain("\"version\":1");

        store.AddPersonMessage(chat.Id, "words");
        var reply = store.BeginReply(chat.Id)!;
        store.EndReply(chat.Id, reply.Number, new ChatReplyEnding
        {
            Outcome = ChatReplyOutcome.Answered,
            Text = "done",
        });
        store.SetAside(chat.Id);
        store.MakeCurrent(chat.Id);

        File.ReadAllBytes(path).Take(before.Length).ShouldBe(before);
        LinesOf(path).Skip(1).ShouldNotContain(line => line.Contains("\"version\"", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("1.5", false)]
    [InlineData("\"x\"", false)]
    [InlineData("null", false)]
    public void Read_VersionMissingOrNotAWholeNumber_IsReadAsOneOrNotUnderstood(string? version, bool understood)
    {
        var path = WriteChat(Card12, "aaaaaaaa", StartedWithVersion(Card12, When, version), Person(When, 1, "hi"));
        var before = File.ReadAllBytes(path);
        var store = New();

        if (understood)
        {
            store.Read("aaaaaaaa")!.Messages.ShouldHaveSingleItem().Text.ShouldBe("hi");
            store.AddPersonMessage("aaaaaaaa", "more")!.Number.ShouldBe(2);
        }
        else
        {
            store.Read("aaaaaaaa").ShouldBeNull();
            store.List().ShouldBeEmpty();
            File.ReadAllBytes(path).ShouldBe(before);
            _logger.Entries.Count(entry => entry.Message.Contains(path, StringComparison.Ordinal)).ShouldBe(1);
        }
    }

    [Fact]
    public void List_FileOfANewerVersion_IsSkippedLeftAloneAndNeverAddedTo()
    {
        var store = New();
        var valid = store.Start(Card13, "a", "m");

        var folder = PlaceFolder(Card12);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, ChatFilePaths.FileNameOf(When, "aaaaaaaa"));
        var newer = string.Join(
            '\n',
            "{\"type\":\"started\",\"at\":\"" + Iso(When) + "\",\"version\":2,\"place\":{\"kind\":\"card\",\"key\":\"acme/one/12\",\"keepsSessions\":false},\"agent\":\"a\",\"model\":\"m\"}",
            "{\"type\":\"person\",\"at\":\"" + Iso(When) + "\",\"n\":1,\"text\":\"future words\"}",
            "{\"type\":\"somethingNew\",\"at\":\"" + Iso(When) + "\",\"value\":1}") + "\n";
        File.WriteAllText(path, newer);
        var before = File.ReadAllBytes(path);

        store.List().Select(chat => chat.ChatId).ShouldBe([valid.Id]);
        store.Read("aaaaaaaa").ShouldBeNull();
        store.FindCurrent(Card12).ShouldBeNull();
        store.AddPersonMessage("aaaaaaaa", "words").ShouldBeNull();
        store.SetAside("aaaaaaaa").ShouldBeFalse();

        var made = store.Start(Card12, "a", "m");

        store.FindCurrent(Card12)!.Id.ShouldBe(made.Id);
        File.ReadAllBytes(path).ShouldBe(before);
        File.ReadAllText(path).ShouldNotContain("\"setAside\"", Case.Sensitive);

        var warnings = _logger.Entries
            .Where(entry => entry.Message.Contains(path, StringComparison.Ordinal))
            .ToList();
        warnings.Count.ShouldBe(1);
        warnings[0].Message.ShouldContain("2", Case.Sensitive);
        warnings[0].Message.ShouldNotContain("future words", Case.Sensitive);

        store.List();
        _logger.Entries.Count(entry => entry.Message.Contains(path, StringComparison.Ordinal)).ShouldBe(1);

        File.WriteAllText(path, newer.Replace("\"version\":2", "\"version\":1", StringComparison.Ordinal));
        New().Read("aaaaaaaa")!.Messages.ShouldHaveSingleItem().Text.ShouldBe("future words");
    }

    private IReadOnlyList<(string Path, string Text)> Files() =>
    [
        .. Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => (Path.GetRelativePath(Root, path), File.ReadAllText(path))),
    ];

    private string PlaceFolder(ChatPlace place) => ChatFilePaths.FolderOf(Root, place);

    private string FileOf(StoredChat chat) =>
        Path.Combine(PlaceFolder(chat.Place), ChatFilePaths.FileNameOf(chat.StartedAt, chat.Id));

    private string FindFileOf(string chatId) =>
        Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .Single(path => ChatFilePaths.IdOf(Path.GetFileName(path)) == chatId);

    private string WriteChat(ChatPlace place, string id, params string[] lines)
    {
        var folder = PlaceFolder(place);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, ChatFilePaths.FileNameOf(When, id));
        File.WriteAllText(path, string.Join('\n', lines) + "\n");
        return path;
    }

    private static IReadOnlyList<string> LinesOf(string path) => File.ReadAllLines(path);

    private static string Started(ChatPlace place, DateTimeOffset at) => StartedWithVersion(place, at, "1");

    private static string StartedWithVersion(ChatPlace place, DateTimeOffset at, string? version)
    {
        var versionPart = version is null ? "" : $",\"version\":{version}";

        return "{\"type\":\"started\",\"at\":\"" + Iso(at) + "\"" + versionPart
            + ",\"place\":{\"kind\":\"" + place.Kind + "\",\"key\":\"" + place.Key
            + "\",\"keepsSessions\":" + (place.KeepsSessions ? "true" : "false")
            + "},\"agent\":\"a\",\"model\":\"m\"}";
    }

    private static string Person(DateTimeOffset at, int number, string text) =>
        "{\"type\":\"person\",\"at\":\"" + Iso(at) + "\",\"n\":" + number
        + ",\"text\":" + JsonSerializer.Serialize(text) + "}";

    private static string ReplyBegan(DateTimeOffset at, int number) =>
        "{\"type\":\"replyBegan\",\"at\":\"" + Iso(at) + "\",\"n\":" + number + "}";

    private static string Event(string type, DateTimeOffset at) =>
        "{\"type\":\"" + type + "\",\"at\":\"" + Iso(at) + "\"}";

    private static string Iso(DateTimeOffset at) =>
        at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
