using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeNetwork.Api.Controllers;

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
public class PageServerController(IPageServerOutput output) : ControllerBase
{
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
