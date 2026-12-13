using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Api.Controllers;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Api.Controllers;

public sealed class ChatsControllerTests
{
    private static readonly ChatPlace CardPlace = ChatPlaces.Card("owner/name", 12);

    private static readonly ChatPlace BoardPlace = ChatPlaces.Board("owner", 3);

    private static readonly DateTimeOffset At = new(2026, 5, 1, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("card", "owner/name/12")]
    [InlineData(" Card ", "Owner/Name/12")]
    public void List_CardPlace_AsksTheStoreForThatPlaceOnly(string kind, string key)
    {
        var store = Substitute.For<IChatStore>();
        var body = new MemoryStream();
        var controller = Built(store, Substitute.For<IChatCoordinator>(), Substitute.For<IChatLiveHub>(), out body);

        store.List(Arg.Any<ChatPlace?>()).Returns([]);

        var result = controller.List(kind, key).Result.ShouldBeOfType<OkObjectResult>();

        store.Received(1).List(CardPlace);
        result.Value.ShouldBeAssignableTo<IReadOnlyList<ChatListing>>();
    }

    [Theory]
    [InlineData("board", "owner/3")]
    [InlineData("board", "Owner/3")]
    public void List_BoardPlace_AsksTheStoreForTheBoardPlace(string kind, string key)
    {
        var store = Substitute.For<IChatStore>();
        var body = new MemoryStream();
        var controller = Built(store, Substitute.For<IChatCoordinator>(), Substitute.For<IChatLiveHub>(), out body);

        store.List(Arg.Any<ChatPlace?>()).Returns([]);

        controller.List(kind, key).Result.ShouldBeOfType<OkObjectResult>();

        store.Received(1).List(BoardPlace);
    }

    [Theory]
    [InlineData("planet", "owner/name/12")]
    [InlineData(null, "owner/name/12")]
    public void List_UnknownKind_Returns400WithTheSentence(string? kind, string key)
    {
        var store = Substitute.For<IChatStore>();
        var body = new MemoryStream();
        var controller = Built(store, Substitute.For<IChatCoordinator>(), Substitute.For<IChatLiveHub>(), out body);

        var result = controller.List(kind, key).Result.ShouldBeOfType<BadRequestObjectResult>();

        JsonOf(result.Value)["error"]!.GetValue<string>()
            .ShouldBe("That is not a place a chat can belong to.");
        store.DidNotReceive().List(Arg.Any<ChatPlace?>());
    }

    [Theory]
    [InlineData("card", "owner/name")]
    [InlineData("card", "owner/name/not-a-number")]
    [InlineData("board", "owner/name/3")]
    [InlineData("board", "owner")]
    public void List_KeyTheKindDoesNotAllow_Returns400(string kind, string key)
    {
        var store = Substitute.For<IChatStore>();
        var body = new MemoryStream();
        var controller = Built(store, Substitute.For<IChatCoordinator>(), Substitute.For<IChatLiveHub>(), out body);

        controller.List(kind, key).Result.ShouldBeOfType<BadRequestObjectResult>();

        store.DidNotReceive().List(Arg.Any<ChatPlace?>());
    }

    [Fact]
    public void Current_ChatExists_ReturnsItWithoutTheSessionName()
    {
        var chat = AStoredChat(session: "distinctive-session");
        var store = Substitute.For<IChatStore>();
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(store, coordinator, Substitute.For<IChatLiveHub>(), out body);

        store.FindCurrent(CardPlace).Returns(chat);
        coordinator.Setup().Returns(new ChatSetup("claude", "test-model", null));

        var result = controller.Current("card", "owner/name/12").Result.ShouldBeOfType<OkObjectResult>();
        var json = JsonOf(result.Value);

        json.ToJsonString().ShouldNotContain("distinctive-session", Case.Sensitive);
        json["chat"]!["id"]!.GetValue<string>().ShouldBe(chat.Id);
        json["uses"]!["agent"]!.GetValue<string>().ShouldBe("claude");
        json["uses"]!["model"]!.GetValue<string>().ShouldBe("test-model");
        json["cannotSendBecause"].ShouldBeNull();
    }

    [Fact]
    public void Current_NoChat_ReturnsWhatANewOneWouldUse()
    {
        var store = Substitute.For<IChatStore>();
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(store, coordinator, Substitute.For<IChatLiveHub>(), out body);

        store.FindCurrent(CardPlace).Returns((StoredChat?)null);
        coordinator.Setup().Returns(new ChatSetup("claude", "test-model", null));

        var result = controller.Current("card", "owner/name/12").Result.ShouldBeOfType<OkObjectResult>();
        var json = JsonOf(result.Value);

        json["chat"].ShouldBeNull();
        json["uses"]!["agent"]!.GetValue<string>().ShouldBe("claude");
        json["uses"]!["model"]!.GetValue<string>().ShouldBe("test-model");
        json["cannotSendBecause"].ShouldBeNull();
    }

    [Theory]
    [InlineData(true, "high", "high")]
    [InlineData(false, "high", "high")]
    [InlineData(true, " MAX ", "max")]
    [InlineData(false, "Xhigh", "xhigh")]
    public void Current_EffortOneOfTheFive_ReturnsItInLowerCaseBesideAgentAndModel(
        bool chatExists,
        string effort,
        string expected)
    {
        var store = Substitute.For<IChatStore>();
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(store, coordinator, Substitute.For<IChatLiveHub>(), out body);

        if (chatExists)
        {
            store.FindCurrent(CardPlace).Returns(AStoredChat());
        }
        else
        {
            store.FindCurrent(CardPlace).Returns((StoredChat?)null);
        }

        coordinator.Setup().Returns(new ChatSetup("claude", "test-model", null));
        coordinator.CurrentEffort().Returns(effort);

        var result = controller.Current("card", "owner/name/12").Result.ShouldBeOfType<OkObjectResult>();
        var json = JsonOf(result.Value);

        json["uses"]!["agent"]!.GetValue<string>().ShouldBe("claude");
        json["uses"]!["model"]!.GetValue<string>().ShouldBe("test-model");
        json["uses"]!["effort"]!.GetValue<string>().ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("banana")]
    [InlineData("ultra")]
    public void Current_EffortNotSetOrNotOneOfTheFive_ReturnsNull(string? effort)
    {
        var store = Substitute.For<IChatStore>();
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(store, coordinator, Substitute.For<IChatLiveHub>(), out body);

        store.FindCurrent(CardPlace).Returns((StoredChat?)null);
        coordinator.Setup().Returns(new ChatSetup("claude", "test-model", null));

        if (effort is null)
        {
            coordinator.CurrentEffort().Returns((string?)null);
        }
        else
        {
            coordinator.CurrentEffort().Returns(effort);
        }

        var result = controller.Current("card", "owner/name/12").Result.ShouldBeOfType<OkObjectResult>();
        var json = JsonOf(result.Value);

        json["uses"].ShouldNotBeNull();
        json["uses"]!["effort"].ShouldBeNull();
    }

    [Theory]
    [InlineData("no-agent", false)]
    [InlineData("not-ready", false)]
    [InlineData("not-ready", true)]
    public void Current_CannotSend_SaysWhyNothingCanBeSent(string reason, bool hasChat)
    {
        var chat = AStoredChat();
        var store = Substitute.For<IChatStore>();
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(store, coordinator, Substitute.For<IChatLiveHub>(), out body);

        store.FindCurrent(CardPlace).Returns(hasChat ? chat : null);
        coordinator.Setup().Returns(reason == "no-agent"
            ? new ChatSetup(null, null, new ChatRefusal(ChatRefusalKind.NoAgent, "No agent is chosen."))
            : new ChatSetup("claude", "test-model", null));
        coordinator.CannotSendNow().Returns(reason == "not-ready"
            ? new ChatRefusal(ChatRefusalKind.NotReady, "The commands are not reachable.")
            : null);

        var result = controller.Current("card", "owner/name/12").Result.ShouldBeOfType<OkObjectResult>();
        var json = JsonOf(result.Value);

        json["cannotSendBecause"]!.GetValue<string>().ShouldBe(
            reason == "no-agent" ? "No agent is chosen." : "The commands are not reachable.");
    }

    [Fact]
    public void Read_SetAsideChat_ReturnsItWhole()
    {
        var chat = AStoredChat(setAsideAt: At.AddMinutes(5));
        var store = Substitute.For<IChatStore>();
        var body = new MemoryStream();
        var controller = Built(store, Substitute.For<IChatCoordinator>(), Substitute.For<IChatLiveHub>(), out body);

        store.Read(chat.Id).Returns(chat);

        var result = controller.Read(chat.Id).Result.ShouldBeOfType<OkObjectResult>();
        var json = JsonOf(result.Value);

        json["id"]!.GetValue<string>().ShouldBe(chat.Id);
        json["isCurrent"]!.GetValue<bool>().ShouldBeFalse();
        json["setAsideAt"].ShouldNotBeNull();
        json["messages"]!.AsArray().Count.ShouldBe(1);
    }

    [Fact]
    public void Read_NoSuchChat_Returns404()
    {
        var store = Substitute.For<IChatStore>();
        var body = new MemoryStream();
        var controller = Built(store, Substitute.For<IChatCoordinator>(), Substitute.For<IChatLiveHub>(), out body);

        store.Read("00000000").Returns((StoredChat?)null);

        var result = controller.Read("00000000").Result.ShouldBeOfType<NotFoundObjectResult>();

        JsonOf(result.Value)["error"]!.GetValue<string>().ShouldBe("There is no such chat.");
    }

    [Fact]
    public void Read_Always_ReturnsNoSessionName()
    {
        var chat = AStoredChat(session: "distinctive-session");
        var store = Substitute.For<IChatStore>();
        var body = new MemoryStream();
        var controller = Built(store, Substitute.For<IChatCoordinator>(), Substitute.For<IChatLiveHub>(), out body);

        store.Read(chat.Id).Returns(chat);

        var result = controller.Read(chat.Id).Result.ShouldBeOfType<OkObjectResult>();

        JsonOf(result.Value).ToJsonString().ShouldNotContain("distinctive-session", Case.Sensitive);
    }

    [Fact]
    public void Send_Started_Returns202WithTheNumbers()
    {
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(Substitute.For<IChatStore>(), coordinator, Substitute.For<IChatLiveHub>(), out body);

        coordinator.Send(CardPlace, "hello", null)
            .Returns(new ChatSendResult(new ChatSent("0000abcd", 3, 4), null));

        var result = controller.Send(new ChatSendRequest("card", "owner/name/12", "hello", null))
            .ShouldBeOfType<AcceptedResult>();

        result.StatusCode.ShouldBe(202);

        var json = JsonOf(result.Value);

        json["chatId"]!.GetValue<string>().ShouldBe("0000abcd");
        json["personMessage"]!.GetValue<int>().ShouldBe(3);
        json["reply"]!.GetValue<int>().ShouldBe(4);
    }

    [Theory]
    [InlineData(ChatRefusalKind.NoMessage, 400)]
    [InlineData(ChatRefusalKind.NoSuchChat, 404)]
    [InlineData(ChatRefusalKind.Busy, 409)]
    [InlineData(ChatRefusalKind.SetAside, 409)]
    [InlineData(ChatRefusalKind.NoAgent, 409)]
    [InlineData(ChatRefusalKind.NotWriting, 409)]
    [InlineData(ChatRefusalKind.NotABoardChat, 409)]
    [InlineData(ChatRefusalKind.NotReady, 503)]
    [InlineData(ChatRefusalKind.CouldNotSave, 500)]
    public void Send_Refused_ReturnsTheStatusForTheRefusal(ChatRefusalKind kind, int status)
    {
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(Substitute.For<IChatStore>(), coordinator, Substitute.For<IChatLiveHub>(), out body);
        var refusal = new ChatRefusal(kind, $"The {kind} sentence.");

        coordinator.Send(CardPlace, "hello", null).Returns(new ChatSendResult(null, refusal));

        var result = controller.Send(new ChatSendRequest("card", "owner/name/12", "hello", null))
            .ShouldBeAssignableTo<ObjectResult>();

        result.StatusCode.ShouldBe(status);
        JsonOf(result.Value)["error"]!.GetValue<string>().ShouldBe(refusal.Sentence);
    }

    [Fact]
    public void Send_Always_PassesPlaceMessageAndTitleOn()
    {
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(Substitute.For<IChatStore>(), coordinator, Substitute.For<IChatLiveHub>(), out body);

        coordinator.Send(CardPlace, "the words  as typed", "the title")
            .Returns(new ChatSendResult(new ChatSent("0000abcd", 1, 2), null));

        controller.Send(new ChatSendRequest("card", "owner/name/12", "the words  as typed", "the title"))
            .ShouldBeOfType<AcceptedResult>();

        coordinator.Received(1).Send(CardPlace, "the words  as typed", "the title");
    }

    [Fact]
    public async Task WatchEvents_TurnRunning_WritesEachEventAsAFrameThenEnds()
    {
        var hub = Substitute.For<IChatLiveHub>();
        var body = new MemoryStream();
        var controller = Built(
            Substitute.For<IChatStore>(), Substitute.For<IChatCoordinator>(), hub, out body);

        hub.WatchAsync("0000abcd", Arg.Any<CancellationToken>()).Returns(Frames(
            new ChatLiveEvent(1, At, 2, ChatLiveKind.Began, null, null, null, null),
            new ChatLiveEvent(2, At, 2, ChatLiveKind.Said, "hello", null, null, null)));

        await controller.WatchEvents("0000abcd", CancellationToken.None);

        var written = Encoding.UTF8.GetString(body.ToArray());

        written.ShouldContain("event: end");
        written.Split("data: ").Length.ShouldBe(4);

        var frames = written.Split('\n')
            .Where(line => line.StartsWith("data: ", StringComparison.Ordinal))
            .Select(line => line["data: ".Length..])
            .ToList();

        frames.Count.ShouldBe(3);

        var began = JsonNode.Parse(frames[0])!;

        began["kind"]!.GetValue<string>().ShouldBe("Began");
        began["sequence"]!.GetValue<int>().ShouldBe(1);
        began["reply"]!.GetValue<int>().ShouldBe(2);
        began["text"].ShouldBeNull();
        began["command"].ShouldBeNull();
        began["result"].ShouldBeNull();
        began["outcome"].ShouldBeNull();

        JsonNode.Parse(frames[1])!["text"]!.GetValue<string>().ShouldBe("hello");
    }

    [Fact]
    public async Task WatchEvents_NoTurnRunning_WritesOnlyTheEndFrame()
    {
        var hub = Substitute.For<IChatLiveHub>();
        var body = new MemoryStream();
        var controller = Built(
            Substitute.For<IChatStore>(), Substitute.For<IChatCoordinator>(), hub, out body);

        hub.WatchAsync("0000abcd", Arg.Any<CancellationToken>()).Returns(Frames());

        await controller.WatchEvents("0000abcd", CancellationToken.None);

        Encoding.UTF8.GetString(body.ToArray()).ShouldBe("event: end\ndata: {}\n\n");
    }

    [Fact]
    public async Task WatchEvents_RequestCancelled_WritesNoEndFrameAndDoesNotStopTheTurn()
    {
        using var stop = new CancellationTokenSource();
        var hub = Substitute.For<IChatLiveHub>();
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(Substitute.For<IChatStore>(), coordinator, hub, out body);

        hub.WatchAsync("0000abcd", Arg.Any<CancellationToken>()).Returns(OneThenStop(stop));

        await controller.WatchEvents("0000abcd", stop.Token);

        var written = Encoding.UTF8.GetString(body.ToArray());

        written.ShouldContain("data: ");
        written.ShouldNotContain("event: end");
        coordinator.DidNotReceive().Stop(Arg.Any<string>());
    }

    [Fact]
    public void Stop_Stopped_Returns204()
    {
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(Substitute.For<IChatStore>(), coordinator, Substitute.For<IChatLiveHub>(), out body);

        coordinator.Stop("0000abcd").Returns(new ChatActionResult(null));

        controller.Stop("0000abcd").ShouldBeOfType<NoContentResult>();
    }

    [Theory]
    [InlineData(ChatRefusalKind.NoSuchChat, 404)]
    [InlineData(ChatRefusalKind.NotWriting, 409)]
    public void Stop_Refused_ReturnsTheStatusForTheRefusal(ChatRefusalKind kind, int status)
    {
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(Substitute.For<IChatStore>(), coordinator, Substitute.For<IChatLiveHub>(), out body);
        var refusal = new ChatRefusal(kind, $"The {kind} sentence.");

        coordinator.Stop("0000abcd").Returns(new ChatActionResult(refusal));

        var result = controller.Stop("0000abcd").ShouldBeAssignableTo<ObjectResult>();

        result.StatusCode.ShouldBe(status);
        JsonOf(result.Value)["error"]!.GetValue<string>().ShouldBe(refusal.Sentence);
    }

    [Fact]
    public void StartFresh_Started_ReturnsTheNewChatWithoutTheSessionName()
    {
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(Substitute.For<IChatStore>(), coordinator, Substitute.For<IChatLiveHub>(), out body);
        var chat = AStoredChat(session: "distinctive-session");

        coordinator.StartFresh(CardPlace).Returns(new ChatStartResult(chat, null));

        var result = controller.StartFresh(new ChatPlaceRequest("card", "owner/name/12"))
            .Result.ShouldBeOfType<OkObjectResult>();
        var json = JsonOf(result.Value);

        json["id"]!.GetValue<string>().ShouldBe(chat.Id);
        json.ToJsonString().ShouldNotContain("distinctive-session", Case.Sensitive);
    }

    [Theory]
    [InlineData(ChatRefusalKind.NoAgent, 409)]
    [InlineData(ChatRefusalKind.CouldNotSave, 500)]
    public void StartFresh_Refused_ReturnsTheStatusForTheRefusal(ChatRefusalKind kind, int status)
    {
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(Substitute.For<IChatStore>(), coordinator, Substitute.For<IChatLiveHub>(), out body);
        var refusal = new ChatRefusal(kind, $"The {kind} sentence.");

        coordinator.StartFresh(CardPlace).Returns(new ChatStartResult(null, refusal));

        var result = controller.StartFresh(new ChatPlaceRequest("card", "owner/name/12"))
            .Result.ShouldBeAssignableTo<ObjectResult>()!;

        result.StatusCode.ShouldBe(status);
        JsonOf(result.Value)["error"]!.GetValue<string>().ShouldBe(refusal.Sentence);
    }

    [Fact]
    public void MakeCurrent_Made_Returns204()
    {
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(Substitute.For<IChatStore>(), coordinator, Substitute.For<IChatLiveHub>(), out body);

        coordinator.MakeCurrent("0000abcd").Returns(new ChatActionResult(null));

        controller.MakeCurrent("0000abcd").ShouldBeOfType<NoContentResult>();
    }

    [Theory]
    [InlineData(ChatRefusalKind.NoSuchChat, 404)]
    [InlineData(ChatRefusalKind.NotABoardChat, 409)]
    public void MakeCurrent_Refused_ReturnsTheStatusForTheRefusal(ChatRefusalKind kind, int status)
    {
        var coordinator = Substitute.For<IChatCoordinator>();
        var body = new MemoryStream();
        var controller = Built(Substitute.For<IChatStore>(), coordinator, Substitute.For<IChatLiveHub>(), out body);
        var refusal = new ChatRefusal(kind, $"The {kind} sentence.");

        coordinator.MakeCurrent("0000abcd").Returns(new ChatActionResult(refusal));

        var result = controller.MakeCurrent("0000abcd").ShouldBeAssignableTo<ObjectResult>();

        result.StatusCode.ShouldBe(status);
        JsonOf(result.Value)["error"]!.GetValue<string>().ShouldBe(refusal.Sentence);
    }

    [Fact]
    public void Places_CardKind_ListsEachCardPlaceThatHoldsAChatOnceInOrder()
    {
        var otherCard = ChatPlaces.Card("acme/shop", 7);
        var store = Substitute.For<IChatStore>();
        var body = new MemoryStream();
        var controller = Built(store, Substitute.For<IChatCoordinator>(), Substitute.For<IChatLiveHub>(), out body);

        store.List().Returns(
        [
            AListing(CardPlace),
            AListing(otherCard),
            AListing(CardPlace),
        ]);

        var result = controller.Places("card").Result.ShouldBeOfType<OkObjectResult>();
        var places = result.Value.ShouldBeOfType<ChatPlacesView>();

        places.Kind.ShouldBe("card");
        places.Keys.ShouldBe(new[] { "acme/shop/7", "owner/name/12" });
        store.Received(1).List(null);
        store.DidNotReceive().List(Arg.Is<ChatPlace>(place => place != null));
    }

    [Fact]
    public void Places_ChatsOfAnotherKind_AreLeftOut()
    {
        var store = Substitute.For<IChatStore>();
        var body = new MemoryStream();
        var controller = Built(store, Substitute.For<IChatCoordinator>(), Substitute.For<IChatLiveHub>(), out body);

        store.List().Returns([AListing(CardPlace), AListing(BoardPlace)]);

        controller.Places("card").Result.ShouldBeOfType<OkObjectResult>()
            .Value.ShouldBeOfType<ChatPlacesView>()
            .Keys.ShouldBe(new[] { "owner/name/12" });

        controller.Places("board").Result.ShouldBeOfType<OkObjectResult>()
            .Value.ShouldBeOfType<ChatPlacesView>()
            .Keys.ShouldBe(new[] { "owner/3" });
    }

    [Fact]
    public void Places_PlaceWhoseOnlyChatIsSetAside_IsStillListed()
    {
        var store = Substitute.For<IChatStore>();
        var body = new MemoryStream();
        var controller = Built(store, Substitute.For<IChatCoordinator>(), Substitute.For<IChatLiveHub>(), out body);

        store.List().Returns([AListing(CardPlace, isCurrent: false)]);

        controller.Places("card").Result.ShouldBeOfType<OkObjectResult>()
            .Value.ShouldBeOfType<ChatPlacesView>()
            .Keys.ShouldBe(new[] { "owner/name/12" });
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("run", false)]
    [InlineData("x/y", false)]
    [InlineData(" Card ", true)]
    public void Places_KindThatIsNeitherCardNorBoard_Returns400WithTheSentence(string? kind, bool isCard)
    {
        var store = Substitute.For<IChatStore>();
        var body = new MemoryStream();
        var controller = Built(store, Substitute.For<IChatCoordinator>(), Substitute.For<IChatLiveHub>(), out body);

        store.List().Returns([]);

        if (isCard)
        {
            controller.Places(kind).Result.ShouldBeOfType<OkObjectResult>();
            store.Received(1).List();
            return;
        }

        var result = controller.Places(kind).Result.ShouldBeOfType<BadRequestObjectResult>();

        JsonOf(result.Value)["error"]!.GetValue<string>()
            .ShouldBe("That is not a place a chat can belong to.");
        store.DidNotReceive().List(Arg.Any<ChatPlace?>());
    }

    [Fact]
    public void Places_NoChats_ReturnsAnEmptyList()
    {
        var store = Substitute.For<IChatStore>();
        var body = new MemoryStream();
        var controller = Built(store, Substitute.For<IChatCoordinator>(), Substitute.For<IChatLiveHub>(), out body);

        store.List().Returns([]);

        controller.Places("card").Result.ShouldBeOfType<OkObjectResult>()
            .Value.ShouldBeOfType<ChatPlacesView>()
            .Keys.ShouldBeEmpty();
    }

    private static ChatListing AListing(ChatPlace place, bool isCurrent = true) =>
        new("0000abcd", place, "claude", "test-model", At, At, isCurrent, 1, "hello");

    private static ChatsController Built(
        IChatStore store,
        IChatCoordinator coordinator,
        IChatLiveHub hub,
        out MemoryStream body)
    {
        var controller = new ChatsController(store, coordinator, hub)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        body = new MemoryStream();
        controller.Response.Body = body;

        return controller;
    }

    private static StoredChat AStoredChat(
        string? session = null,
        DateTimeOffset? setAsideAt = null) =>
        new(
            "0000abcd",
            CardPlace,
            "claude",
            "test-model",
            session,
            At,
            At,
            setAsideAt,
            [new ChatMessage(1, ChatSpeaker.Person, "hello", At, null, null, null, null, [])]);

    private static async IAsyncEnumerable<ChatLiveEvent> Frames(params ChatLiveEvent[] frames)
    {
        foreach (var frame in frames)
        {
            yield return frame;
        }

        await Task.CompletedTask;
    }

    private static async IAsyncEnumerable<ChatLiveEvent> OneThenStop(CancellationTokenSource stop)
    {
        yield return new ChatLiveEvent(1, At, 1, ChatLiveKind.Began, null, null, null, null);

        stop.Cancel();

        await Task.CompletedTask;
    }

    private static JsonNode JsonOf(object? value) =>
        JsonNode.Parse(JsonSerializer.Serialize(
            value, new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
}
