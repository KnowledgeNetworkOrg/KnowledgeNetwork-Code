using System.Text;

namespace KnowledgeNetwork.Orchestration.Startup;

/// <summary>
/// The right-hand terminal pane: shows the page server's output by holding a connection to the
/// engine open and printing what arrives.
/// </summary>
/// <remarks>
/// <b>Why a connection rather than a file.</b> Owning a process and displaying it cannot both
/// belong to the terminal — the engine has to be the page server's parent for Windows to guarantee
/// they stop together, and only the parent can hear it. Routing the lines through a file solved
/// that at the price of a file in the middle of a live display: it outlived the session, so the
/// pane opened showing every previous one. A connection has no such past.
///
/// <b>Why this is the tool's own program rather than a shell command.</b> A one-line command with a
/// general-purpose fetch tool would do the fetching, but everything around it — the code page the
/// text is decoded with, waiting for an engine that is still starting, saying so in words, and
/// reattaching when the engine restarts — would have to be escaped through a batch file, which is
/// exactly where this launcher has already been bitten once. It also leaves the tool with no
/// opinion about which utilities a machine happens to have.
///
/// <b>Why it never gives up.</b> The pane opens at the same instant the engine does, so its first
/// second is always a failure to connect; and during development the engine is restarted
/// constantly. Both are the ordinary state of this pane, not errors, so it waits rather than
/// exiting — a pane that exits closes, taking what it had shown with it.
/// </remarks>
public static class PageServerWatch
{
    /// <summary>The switch that turns this program into the watching pane.</summary>
    public const string Switch = "--watch-page-server";

    /// <summary>Where the engine serves the page server's output.</summary>
    public const string Path = "/api/page-server/output";

    private static readonly TimeSpan BetweenAttempts = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The variable Windows Terminal sets in every program it hosts. The only way this pane has of
    /// telling, from the inside, whether it is in a terminal whose panes can be resized at all.
    /// </summary>
    public const string WindowsTerminalMarker = "WT_SESSION";

    /// <summary>How to change this pane's width, said once at the top of it.</summary>
    public const string ResizeHint = "Alt+Shift and Left or Right resizes this pane.";

    /// <summary>Says how to resize the pane, before it has connected to anything.</summary>
    /// <remarks>
    /// Said here rather than sent down the connection, because the divider belongs to the terminal
    /// and has nothing to do with the page server. The same stream is what a desktop shell will read
    /// later, and a keystroke belonging to the program it replaces would be noise in it.
    /// <para>
    /// Only where that keystroke exists. Windows Terminal is the only host the launcher opens this
    /// pane in, but the program can be run by hand in a plain console, and an instruction that does
    /// nothing is worse than no instruction.
    /// </para>
    /// <para>
    /// It scrolls away once the page server has said more than fits, which is accepted: it is worth
    /// reading on the first run and clutter on the hundredth.
    /// </para>
    /// </remarks>
    public static void WriteResizeHint(TextWriter say) =>
        WriteResizeHint(say, Environment.GetEnvironmentVariable(WindowsTerminalMarker));

    /// <inheritdoc cref="WriteResizeHint(TextWriter)"/>
    /// <param name="say">Where this pane's text goes.</param>
    /// <param name="windowsTerminalSession">
    /// What <see cref="WindowsTerminalMarker"/> held, or nothing where it was unset.
    /// </param>
    public static void WriteResizeHint(TextWriter say, string? windowsTerminalSession)
    {
        if (string.IsNullOrWhiteSpace(windowsTerminalSession))
        {
            return;
        }

        say.WriteLine(ResizeHint);
        say.WriteLine();
    }

    /// <summary>Follows the engine's page-server output until the pane is closed.</summary>
    /// <returns>
    /// Always zero. There is no failure this pane can report usefully: it is a window onto
    /// something else, and that something else reports its own troubles in the other pane.
    /// </returns>
    public static async Task<int> FollowAsync(
        TextWriter say,
        string engineUrl,
        CancellationToken cancellationToken)
    {
        var url = $"{engineUrl.TrimEnd('/')}{Path}";

        // No timeout, because this request is meant to never finish. The default would abort a
        // healthy connection after a hundred quiet seconds, which is most of them.
        using var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

        var everConnected = false;
        var saidWaiting = false;

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var response = await client.GetAsync(
                    url,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken);

                response.EnsureSuccessStatusCode();

                everConnected = true;
                saidWaiting = false;

                await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var reader = new StreamReader(body, Encoding.UTF8);

                while (await reader.ReadLineAsync(cancellationToken) is { } line)
                {
                    say.WriteLine(line);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception)
            {
                // Deliberately unreported. Every way this fails means the same thing to whoever is
                // looking at the pane — the engine is not there yet, or is not there any more — and
                // that is said once below, in words, rather than once a second as an exception.
            }

            if (!saidWaiting)
            {
                say.WriteLine();
                say.WriteLine(everConnected
                    ? "The engine stopped. This pane will pick up again if it comes back."
                    : "Waiting for the engine...");
                saidWaiting = true;
            }

            try
            {
                await Task.Delay(BetweenAttempts, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        return 0;
    }

    /// <summary>The engine's address as the launcher passed it, or the address it defaults to.</summary>
    public static string EngineAddressFrom(string[] args)
    {
        var at = Array.IndexOf(args, Switch);

        return at >= 0 && at + 1 < args.Length && args[at + 1].StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? args[at + 1]
            : "http://localhost:5000";
    }
}
