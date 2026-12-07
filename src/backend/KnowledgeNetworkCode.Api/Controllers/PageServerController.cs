using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetworkCode.Api.Controllers;

/// <summary>
/// Hands out the page server's output, live, to whatever is showing it.
/// </summary>
/// <remarks>
/// The engine starts the page server and is therefore the only thing that can hear it — see
/// <see cref="PageServerOutput"/> for why that is not negotiable. This is how anything else gets to
/// see it: today a terminal pane beside the engine's own, later whatever a desktop shell draws.
/// </remarks>
[ApiController]
[Route("api/page-server")]
public class PageServerController(IPageServerOutput output, IPageServer pageServer) : ControllerBase
{
    /// <summary>Where to point a browser, and whether there is anything there to point it at.</summary>
    /// <remarks>
    /// <b>Who asks this, and why it cannot be worked out from outside.</b> Whatever starts this
    /// tool has to decide whether to start it at all: an engine already running holds its own
    /// program file open, so compiling on top of one fails, and the honest move is to hand over to
    /// the copy that is already there. Reaching this at all proves an engine is up; what it
    /// answers is the one thing the asker cannot know on its own, because the board's address is a
    /// setting its owner may change.
    /// <para>
    /// <b>One line: a word for what is happening, then the address.</b> Plain text for the same
    /// reason the live output beside it is — the things that ask are a batch file today and a
    /// desktop shell later, and neither gains anything from unwrapping two fields.
    /// </para>
    /// <para>
    /// <b>Three answers, because the advice differs.</b> A board that is serving can be handed over
    /// to. A board that is still coming up should be waited for — a start takes seconds, longer on
    /// a fresh machine, and telling somebody to close the window when they only had to wait costs
    /// them the session they already had. A board that is absent means this engine is serving no
    /// board at all, and the honest advice is to close it and start again. Collapsing the middle
    /// case into the last one is the mistake worth avoiding here.
    /// </para>
    /// </remarks>
    [HttpGet("address")]
    [Produces("text/plain")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Address(CancellationToken cancellationToken)
    {
        var address = await pageServer.AddressAsync(cancellationToken);

        if (address.State == BoardState.Starting)
        {
            // Said in the protocol's own terms as well as in the body, so that anything speaking
            // only HTTP still learns this is temporary rather than a refusal.
            Response.Headers.RetryAfter = "3";
        }

        return new ContentResult
        {
            Content = $"{Word(address.State)} {address.Url}",
            ContentType = "text/plain; charset=utf-8",
            StatusCode = address.State == BoardState.Serving
                ? StatusCodes.Status200OK
                : StatusCodes.Status503ServiceUnavailable,
        };
    }

    /// <summary>The word each state travels as.</summary>
    /// <remarks>
    /// Spelled out rather than taken from the name of the value, because these three words are a
    /// contract with whatever is reading them. Renaming a value inside this codebase must not
    /// quietly change what a start script matches on.
    /// </remarks>
    private static string Word(BoardState state) => state switch
    {
        BoardState.Serving => "serving",
        BoardState.Starting => "starting",
        _ => "absent",
    };

    /// <summary>
    /// Everything the page server has said this session, then everything it says from here on.
    /// </summary>
    /// <remarks>
    /// Plain text rather than the server-sent-events format the run transcripts use, because the
    /// thing reading this prints it to a terminal. Events would wrap every line in a format meant
    /// for a browser to unwrap, and there is nothing here to unwrap: a line of output is already
    /// the whole message.
    /// <para>
    /// Only ends when the caller walks away or the engine stops. The page server stopping arrives
    /// as a line saying so, because it can be restarted underneath a watcher that should not have
    /// to notice.
    /// </para>
    /// </remarks>
    [HttpGet("output")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task Output(CancellationToken cancellationToken)
    {
        Response.ContentType = "text/plain; charset=utf-8";
        Response.Headers.CacheControl = "no-cache";

        // Both said out loud rather than left to a default. Anything that buffers between here and
        // the pane — the response body's own buffer, or something in front of the API — would hold
        // lines back until enough had piled up to be worth sending, which is the entire delay this
        // endpoint exists to remove.
        Response.Headers["X-Accel-Buffering"] = "no";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        // Sent before anything else, so a pane that has just connected shows that it has. The page
        // server may say nothing for several seconds after this, and on a machine where it was
        // already running it may say nothing at all — a blank pane should not be the only evidence
        // of either.
        await Response.WriteAsync("--- page server, live from the engine ---\n", cancellationToken);
        await Response.Body.FlushAsync(cancellationToken);

        await foreach (var line in output.WatchAsync(cancellationToken))
        {
            await Response.WriteAsync(line + "\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
        }
    }
}
