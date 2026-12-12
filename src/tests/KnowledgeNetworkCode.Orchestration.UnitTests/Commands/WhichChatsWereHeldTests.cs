using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.Agents;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Commands;

public sealed class WhichChatsWereHeldTests : IDisposable
{
    private static readonly ChatPlace Card12 = ChatPlaces.Card("acme/one", 12);

    private static readonly ChatPlace Card13 = ChatPlaces.Card("acme/one", 13);

    private static readonly ChatPlace Board5 = ChatPlaces.Board("acme", 5);

    private static readonly Caller BoardChat =
        new("chat-one", "Chat one", CallerKind.Chat, ChatPlaces.BoardKind);

    private readonly StoredChats _chats = new();

    public static TheoryData<IReadOnlyDictionary<string, string>, string> BadInputs { get; } = new()
    {
        { Input(("repository", "acme")), "repository" },
        { Input(("repository", "acme/one/two")), "repository" },
        { Input(("repository", "acme/ one")), "repository" },
        { Input(("repository", "acme/one"), ("number", "0")), "number" },
        { Input(("repository", "acme/one"), ("number", "-1")), "number" },
        { Input(("repository", "acme/one"), ("number", "abc")), "number" },
        { Input(("repository", "acme/one"), ("number", "1.5")), "number" },
        { Input(("number", "12")), "number" },
        { Input(("kind", "run")), "kind" },
        { Input(("kind", "Board")), "kind" },
        { Input(("repository", "acme/one"), ("kind", "board")), "kind" },
        { Input(("skip", "-1")), "skip" },
        { Input(("skip", "x")), "skip" },
    };

    public static TheoryData<IReadOnlyDictionary<string, string>> EmptyInputs { get; } = new()
    {
        Input(),
        Input(("repository", "")),
        Input(("number", "")),
        Input(("kind", "")),
        Input(("skip", "")),
        Input(("repository", "acme/one!"), ("number", "12")),
        Input(("repository", "acme/" + new string('a', 101)), ("number", "12")),
    };

    public void Dispose() => _chats.Dispose();

    [Theory]
    [MemberData(nameof(EmptyInputs))]
    public async Task RunAsync_NoChatsHeld_AnswersAnEmptyList(IReadOnlyDictionary<string, string> inputs)
    {
        var answer = await RunAsync(inputs);

        var list = answer.Facts.ShouldBeOfType<HeldChatList>();

        list.Total.ShouldBe(0);
        list.Skipped.ShouldBe(0);
        list.Next.ShouldBeNull();
        list.Chats.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_ChatsAtSeveralPlaces_ListsMostRecentlyUsedFirstWithPlaceDatesCountAndFirstQuestion()
    {
        var earlier = _chats.Start(Card12);
        _chats.Exchange(earlier, "the earlier question", "the earlier answer");
        var card = _chats.Start(Card12);
        var longQuestion = new string('q', 500);
        _chats.Exchange(card, longQuestion, "the card answer");
        var board = _chats.Start(Board5);
        _chats.Exchange(board, "the board question", "the board answer");

        var stored = _chats.Store.List();
        var list = (await RunAsync(Input())).Facts.ShouldBeOfType<HeldChatList>();

        list.Total.ShouldBe(3);
        list.Skipped.ShouldBe(0);
        list.Next.ShouldBeNull();
        list.Chats.Select(row => row.Chat).ShouldBe(stored.Select(found => found.ChatId));

        foreach (var row in list.Chats)
        {
            var found = stored.Single(listing => listing.ChatId == row.Chat);

            row.StartedAt.ShouldBe(found.StartedAt);
            row.LastUsedAt.ShouldBe(found.LastUsedAt);
            row.MessageCount.ShouldBe(found.MessageCount);
            row.FirstQuestion.ShouldBe(found.FirstQuestion);
        }

        var cardRow = list.Chats.Single(row => row.Chat == card);

        cardRow.Kind.ShouldBe(ChatPlaces.CardKind);
        cardRow.Key.ShouldBe("acme/one/12");
        cardRow.Repository.ShouldBe("acme/one");
        cardRow.Number.ShouldBe(12);
        cardRow.Board.ShouldBeNull();
        cardRow.IsCurrent.ShouldBeTrue();
        cardRow.MessageCount.ShouldBe(2);
        cardRow.FirstQuestion.ShouldBe(new string('q', 200) + "…");

        var earlierRow = list.Chats.Single(row => row.Chat == earlier);

        earlierRow.IsCurrent.ShouldBeFalse();

        var boardRow = list.Chats.Single(row => row.Chat == board);

        boardRow.Kind.ShouldBe(ChatPlaces.BoardKind);
        boardRow.Key.ShouldBe("acme/5");
        boardRow.Repository.ShouldBeNull();
        boardRow.Number.ShouldBeNull();
        boardRow.Board.ShouldBe("acme/5");
        boardRow.IsCurrent.ShouldBeTrue();
    }

    [Fact]
    public async Task RunAsync_ChatWithNoMessage_IsLeftOut()
    {
        var empty = _chats.Start(Card12);
        var spoken = _chats.Start(Card13);
        _chats.Exchange(spoken, "a question", "an answer");

        var list = (await RunAsync(Input())).Facts.ShouldBeOfType<HeldChatList>();

        list.Total.ShouldBe(1);
        list.Chats.Select(row => row.Chat).ShouldBe(new[] { spoken });
        list.Chats.ShouldNotContain(row => row.Chat == empty);
    }

    [Fact]
    public async Task RunAsync_RepositoryAndNumber_ListsOnlyThatCardsChatsEarlierOnesIncluded()
    {
        var first = _chats.Start(Card12);
        _chats.Exchange(first, "first on the card", "an answer");
        var second = _chats.Start(Card12);
        _chats.Exchange(second, "second on the card", "an answer");
        var otherCard = _chats.Start(Card13);
        _chats.Exchange(otherCard, "another card", "an answer");
        var otherRepository = _chats.Start(ChatPlaces.Card("beta/two", 12));
        _chats.Exchange(otherRepository, "another repository", "an answer");
        var board = _chats.Start(Board5);
        _chats.Exchange(board, "a board chat", "an answer");

        var list = (await RunAsync(Input(("repository", "acme/one"), ("number", "12"))))
            .Facts.ShouldBeOfType<HeldChatList>();

        list.Total.ShouldBe(2);
        list.Chats.Select(row => row.Chat).ShouldBe(new[] { second, first });
        list.Chats.ShouldAllBe(row => row.Repository == "acme/one" && row.Number == 12);
    }

    [Theory]
    [InlineData("acme/one")]
    [InlineData("ACME/One")]
    public async Task RunAsync_RepositoryOnly_ListsCardChatsOfThatRepositoryInAnyCase(string repository)
    {
        var first = _chats.Start(Card12);
        _chats.Exchange(first, "first on the card", "an answer");
        var second = _chats.Start(Card13);
        _chats.Exchange(second, "another card", "an answer");
        var otherRepository = _chats.Start(ChatPlaces.Card("beta/two", 12));
        _chats.Exchange(otherRepository, "another repository", "an answer");
        var board = _chats.Start(Board5);
        _chats.Exchange(board, "a board chat", "an answer");

        var list = (await RunAsync(Input(("repository", repository))))
            .Facts.ShouldBeOfType<HeldChatList>();

        list.Total.ShouldBe(2);
        list.Chats.Select(row => row.Chat).ShouldBe(new[] { second, first });
        list.Chats.ShouldAllBe(row => row.Kind == ChatPlaces.CardKind && row.Repository == "acme/one");
    }

    [Theory]
    [InlineData("card")]
    [InlineData("board")]
    public async Task RunAsync_KindGiven_ListsOnlyChatsHeldAtThatKind(string kind)
    {
        var card = _chats.Start(Card12);
        _chats.Exchange(card, "a card chat", "an answer");
        var board = _chats.Start(Board5);
        _chats.Exchange(board, "a board chat", "an answer");

        var list = (await RunAsync(Input(("kind", kind)))).Facts.ShouldBeOfType<HeldChatList>();

        list.Total.ShouldBe(1);
        list.Chats.ShouldHaveSingleItem().Kind.ShouldBe(kind);
    }

    [Theory]
    [MemberData(nameof(BadInputs))]
    public async Task RunAsync_InputNotUsable_RefusesAsWrongInputNamingIt(
        IReadOnlyDictionary<string, string> inputs,
        string named)
    {
        var store = Substitute.For<IChatStore>();
        var answer = await new WhichChatsWereHeld(store).RunAsync(
            new CommandCall(BoardChat, inputs), CancellationToken.None);

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.WrongInput);
        answer.Refusal.Sentence.ShouldContain(named);

        store.DidNotReceive().List(Arg.Any<ChatPlace?>());
    }

    [Fact]
    public async Task RunAsync_MoreChatsThanOneAnswerHolds_PagesWithSkipAndNext()
    {
        for (var number = 1; number <= 35; number++)
        {
            var chat = _chats.Start(ChatPlaces.Card("acme/one", number));
            _chats.Exchange(chat, $"question {number}", "an answer");
        }

        var stored = _chats.Store.List();
        var first = (await RunAsync(Input())).Facts.ShouldBeOfType<HeldChatList>();

        first.Total.ShouldBe(35);
        first.Chats.Count.ShouldBe(WhichChatsWereHeld.ChatsPerAnswer);
        first.Next.ShouldBe(WhichChatsWereHeld.ChatsPerAnswer);
        first.Chats.Select(row => row.Chat)
            .ShouldBe(stored.Take(WhichChatsWereHeld.ChatsPerAnswer).Select(found => found.ChatId));

        var second = (await RunAsync(Input(("skip", "30")))).Facts.ShouldBeOfType<HeldChatList>();

        second.Total.ShouldBe(35);
        second.Skipped.ShouldBe(30);
        second.Chats.Count.ShouldBe(5);
        second.Next.ShouldBeNull();
        second.Chats.Select(row => row.Chat)
            .ShouldBe(stored.Skip(30).Select(found => found.ChatId));

        var pastTheEnd = (await RunAsync(Input(("skip", "90")))).Facts.ShouldBeOfType<HeldChatList>();

        pastTheEnd.Chats.ShouldBeEmpty();
        pastTheEnd.Next.ShouldBeNull();

        var huge = (await RunAsync(Input(("skip", int.MaxValue.ToString())))).Facts
            .ShouldBeOfType<HeldChatList>();

        huge.Chats.ShouldBeEmpty();
        huge.Next.ShouldBeNull();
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

        var answer = await RunAsync(Input());
        var written = answer.Json();

        written.ShouldNotContain("agent-ZEBRA");
        written.ShouldNotContain("model-QUOKKA");
        written.ShouldNotContain("ses-WOMBAT");
        written.ShouldNotContain("marker_command");
        written.ShouldNotContain("12.3456");
    }

    private Task<CommandAnswer> RunAsync(IReadOnlyDictionary<string, string> inputs) =>
        new WhichChatsWereHeld(_chats.Store).RunAsync(
            new CommandCall(BoardChat, inputs), CancellationToken.None);

    private static IReadOnlyDictionary<string, string> Input(
        params (string Name, string Value)[] pairs) =>
        pairs.ToDictionary(pair => pair.Name, pair => pair.Value);
}
