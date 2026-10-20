using System.Net;
using System.Text;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Tests.Support.Conditions;

namespace KnowledgeNetwork.Orchestration.Tests.Support.Fakes;

/// <summary>
/// A real HTTP listener in front of <see cref="ButtonServer.Answer"/>, for the tests that run a
/// real agent: only a socket lets Claude Code and opencode reach the button the way they do.
/// </summary>
/// <remarks>
/// Bound to <c>localhost</c> rather than <c>127.0.0.1</c>: Windows lets an ordinary user listen on
/// the name, where the loopback address was refused on the owner's machine.
/// </remarks>
internal sealed class ButtonListener : IDisposable
{
    private readonly ButtonServer _server;
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _closing = new();
    private readonly Task _loop;

    private ButtonListener(ButtonServer server, HttpListener listener)
    {
        _server = server;
        _listener = listener;

        Address = listener.Prefixes.Single().TrimEnd('/');
        server.EngineAddress = Address;

        _loop = Task.Run(AcceptAsync);
    }

    /// <summary>The address the agent is handed, without the trailing slash.</summary>
    public string Address { get; }

    /// <summary>Starts listening on a free port and points <paramref name="server"/> at it.</summary>
    public static ButtonListener Start(ButtonServer server)
    {
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{LocalAddresses.FreePort()}/");
        listener.Start();

        return new ButtonListener(server, listener);
    }

    private async Task AcceptAsync()
    {
        while (!_closing.IsCancellationRequested)
        {
            HttpListenerContext context;

            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception)
            {
                // The listener was stopped at the end of the test, which is how this loop ends.
                return;
            }

            try
            {
                await AnswerAsync(context);
            }
            catch (Exception)
            {
                // A connection that closed under us is not a test failure.
            }
        }
    }

    private async Task AnswerAsync(HttpListenerContext context)
    {
        if (context.Request.HttpMethod == "GET")
        {
            context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
            context.Response.Close();
            return;
        }

        if (context.Request.HttpMethod == "DELETE")
        {
            context.Response.StatusCode = (int)HttpStatusCode.OK;
            context.Response.Close();
            return;
        }

        using var reader = new StreamReader(context.Request.InputStream);
        var body = await reader.ReadToEndAsync();

        var reply = _server.Answer(TokenOf(context.Request.Url?.AbsolutePath ?? ""), body);

        context.Response.StatusCode = reply.Status;

        if (reply.Body is { } json)
        {
            context.Response.ContentType = "application/json";
            var bytes = Encoding.UTF8.GetBytes(json);
            await context.Response.OutputStream.WriteAsync(bytes);
        }

        context.Response.Close();
    }

    private static string TokenOf(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

        return parts is ["buttons", var token, "mcp"] ? token : "";
    }

    public void Dispose()
    {
        _closing.Cancel();
        _listener.Stop();
        _listener.Close();
        _closing.Dispose();
    }
}
