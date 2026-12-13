using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Chats.ChatModel;
using KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetworkCode.Api.Controllers;

/// <summary>
/// The chats this computer holds, and the turn a page asks the backend to run.
/// </summary>
/// <remarks>
/// A place is a kind and a key, so these addresses serve a card's chat box and a board's general
/// chat alike without knowing which is which. They never remove or rename a chat: the person
/// manages the folder, and starting a fresh chat is the one thing that sets an old one aside.
/// </remarks>
[ApiController]
[Route("api/chats")]
public class ChatsController(
    IChatStore store,
    IChatCoordinator coordinator,
    IChatLiveHub hub) : ControllerBase
{
    private const string NotAPlaceSentence = "That is not a place a chat can belong to.";

    private const string NoSuchChatSentence = "There is no such chat.";

    /// <summary>
    /// The same casing and enum style as the rest of this API's JSON, chosen here because this
    /// one action writes its body by hand: a server-sent-events stream has a different lifetime
    /// than anything <c>ActionResult</c> models.
    /// </summary>
    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The place's chats, most recent first.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ChatListing>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<IReadOnlyList<ChatListing>> List(
        [FromQuery] string? kind,
        [FromQuery] string? key) =>
        PlaceOf(kind, key) is { } place
            ? Ok(store.List(place))
            : BadRequest(new { error = NotAPlaceSentence });

    /// <summary>The place's current chat, what a new one would use, and why nothing can be sent.</summary>
    [HttpGet("current")]
    [ProducesResponseType(typeof(ChatCurrentView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<ChatCurrentView> Current(
        [FromQuery] string? kind,
        [FromQuery] string? key)
    {
        if (PlaceOf(kind, key) is not { } place)
        {
            return BadRequest(new { error = NotAPlaceSentence });
        }

        var chat = store.FindCurrent(place);
        var setup = coordinator.Setup();
        var effort = ClaudeCodeHarness.KnownChatEffort(coordinator.CurrentEffort());

        var uses = chat is not null
            ? new ChatUsesView(chat.Agent, chat.Model, effort)
            : setup.Agent is { } agent && setup.Model is { } model
                ? new ChatUsesView(agent, model, effort)
                : null;

        // The engine's address is the one thing Send checks first, so its refusal wins.
        var cannotSendBecause = coordinator.CannotSendNow()?.Sentence
            ?? (chat is null ? setup.CannotStart?.Sentence : null);

        return Ok(new ChatCurrentView(chat is null ? null : ChatView.Of(chat), uses, cannotSendBecause));
    }

    /// <summary>One chat, current or set aside, whole.</summary>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(ChatView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<ChatView> Read(string id) =>
        store.Read(id) is { } chat
            ? Ok(ChatView.Of(chat))
            : NotFound(new { error = NoSuchChatSentence });

    /// <summary>Stores the person's message and starts the backend turn that answers it.</summary>
    [HttpPost("send")]
    [ProducesResponseType(typeof(ChatSendAnswer), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public IActionResult Send([FromBody] ChatSendRequest request)
    {
        if (PlaceOf(request.Kind, request.Key) is not { } place)
        {
            return BadRequest(new { error = NotAPlaceSentence });
        }

        var result = coordinator.Send(place, request.Message, request.Title);

        if (result.Refused is { } refusal)
        {
            return Refused(refusal);
        }

        var sent = result.Sent!;

        return Accepted(new ChatSendAnswer(sent.ChatId, sent.PersonMessage, sent.Reply));
    }

    /// <summary>
    /// The live feed of the chat's running turn, as server-sent events.
    /// </summary>
    /// <remarks>
    /// The page that watches does not own the turn: it leaving never stops it. The id is handed
    /// to the hub as typed, and the hub compares ids exactly, so a page sends the id as the store
    /// gave it. With no turn running the address writes only the end frame.
    /// </remarks>
    [HttpGet("{id}/events")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task WatchEvents(string id, CancellationToken cancellationToken)
    {
        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";

        // Said out loud rather than left to a default: anything that buffers between here and a
        // browser would otherwise hold events back until enough had piled up to be worth sending.
        Response.Headers["X-Accel-Buffering"] = "no";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        await Response.Body.FlushAsync(cancellationToken);

        await foreach (var next in hub.WatchAsync(id, cancellationToken))
        {
            var json = JsonSerializer.Serialize(next, WireOptions);

            await Response.WriteAsync($"data: {json}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
        }

        // Reached when the hub ended the feed, not when the page walked away: a cancelled request
        // has nobody left to write to.
        if (!cancellationToken.IsCancellationRequested)
        {
            await Response.WriteAsync("event: end\ndata: {}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
        }
    }

    /// <summary>Stops the chat's running reply, if it has one.</summary>
    [HttpPost("{id}/stop")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public IActionResult Stop(string id) => Answered(coordinator.Stop(id));

    /// <summary>Starts a new chat at the place, setting the place's current chat aside.</summary>
    [HttpPost("start-fresh")]
    [ProducesResponseType(typeof(ChatView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public ActionResult<ChatView> StartFresh([FromBody] ChatPlaceRequest request)
    {
        if (PlaceOf(request.Kind, request.Key) is not { } place)
        {
            return BadRequest(new { error = NotAPlaceSentence });
        }

        var result = coordinator.StartFresh(place);

        if (result.Refused is { } refusal)
        {
            return Refused(refusal);
        }

        return Ok(ChatView.Of(result.Chat!));
    }

    /// <summary>Makes a set-aside board chat the place's current chat again.</summary>
    [HttpPost("{id}/make-current")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public IActionResult MakeCurrent(string id) => Answered(coordinator.MakeCurrent(id));

    /// <summary>The keys of this computer's places of one kind that hold a chat.</summary>
    [HttpGet("places")]
    [ProducesResponseType(typeof(ChatPlacesView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<ChatPlacesView> Places([FromQuery] string? kind)
    {
        var kindText = kind?.Trim().ToLowerInvariant();

        if (kindText != ChatPlaces.CardKind && kindText != ChatPlaces.BoardKind)
        {
            return BadRequest(new { error = NotAPlaceSentence });
        }

        var keys = store.List()
            .Where(listing => listing.Place.Kind == kindText)
            .Select(listing => listing.Place.Key)
            .Distinct()
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToList();

        return Ok(new ChatPlacesView(kindText, keys));
    }

    /// <summary>
    /// The place a request names, or null when no place is spelled that way. Trimming and
    /// lower-casing the kind and the key here is the one place either happens.
    /// </summary>
    private static ChatPlace? PlaceOf(string? kind, string? key)
    {
        var kindText = kind?.Trim().ToLowerInvariant();
        var keyText = key?.Trim().ToLowerInvariant();

        if (string.IsNullOrEmpty(kindText) || string.IsNullOrEmpty(keyText))
        {
            return null;
        }

        var parts = keyText.Split('/');

        try
        {
            return kindText switch
            {
                ChatPlaces.CardKind when parts.Length == 3 && WholeNumber(parts[2]) is { } number
                    => ChatPlaces.Card($"{parts[0]}/{parts[1]}", number),
                ChatPlaces.BoardKind when parts.Length == 2 && WholeNumber(parts[1]) is { } number
                    => ChatPlaces.Board(parts[0], number),
                _ => null,
            };
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static int? WholeNumber(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;

    private IActionResult Answered(ChatActionResult result) =>
        result.Refused is { } refusal ? Refused(refusal) : NoContent();

    private ObjectResult Refused(ChatRefusal refusal)
    {
        var status = refusal.Kind switch
        {
            ChatRefusalKind.NoMessage => StatusCodes.Status400BadRequest,
            ChatRefusalKind.NoSuchChat => StatusCodes.Status404NotFound,
            ChatRefusalKind.NotReady => StatusCodes.Status503ServiceUnavailable,
            ChatRefusalKind.CouldNotSave => StatusCodes.Status500InternalServerError,
            _ => StatusCodes.Status409Conflict,
        };

        return StatusCode(status, new { error = refusal.Sentence });
    }
}

/// <summary>One chat as the page draws it, with the session name left off.</summary>
public sealed record ChatView(
    string Id,
    ChatPlaceView Place,
    string Agent,
    string Model,
    DateTimeOffset StartedAt,
    DateTimeOffset LastUsedAt,
    DateTimeOffset? SetAsideAt,
    bool IsCurrent,
    IReadOnlyList<ChatMessage> Messages)
{
    public static ChatView Of(StoredChat chat) =>
        new(
            chat.Id,
            new ChatPlaceView(chat.Place.Kind, chat.Place.Key),
            chat.Agent,
            chat.Model,
            chat.StartedAt,
            chat.LastUsedAt,
            chat.SetAsideAt,
            chat.IsCurrent,
            chat.Messages);
}

/// <summary>Where a chat is held, as the wire carries it.</summary>
public sealed record ChatPlaceView(string Kind, string Key);

/// <summary>The agent, model and effort level a chat uses, or a new one would.</summary>
public sealed record ChatUsesView(string Agent, string Model, string? Effort);

/// <summary>The place's current chat, what a new one would use, and why nothing can be sent.</summary>
public sealed record ChatCurrentView(ChatView? Chat, ChatUsesView? Uses, string? CannotSendBecause);

/// <summary>A message the page sends, with the card's title for a card that has no run.</summary>
public sealed record ChatSendRequest(string? Kind, string? Key, string? Message, string? Title);

/// <summary>A place the page names, as a request body.</summary>
public sealed record ChatPlaceRequest(string? Kind, string? Key);

/// <summary>The numbers of the person's message and the reply that will answer it.</summary>
public sealed record ChatSendAnswer(string ChatId, int PersonMessage, int Reply);

/// <summary>The keys of this computer's places of one kind that hold a chat.</summary>
public sealed record ChatPlacesView(string Kind, IReadOnlyList<string> Keys);
