using System.Diagnostics;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Startup;

/// <summary>Raised when the page could not be got running, with a sentence saying why.</summary>
/// <remarks>
/// Carries the last of the dev server's own output when there is any. The reason a page server
/// refuses to start is nearly always in its own words — a port taken, a syntax error, a missing
/// dependency — and paraphrasing that into "startup failed" throws away the only useful part.
/// </remarks>
public sealed class PageServerException(string message, string? recentOutput = null)
    : Exception(message)
{
    public string? RecentOutput { get; } = recentOutput;
}

/// <summary>How the page server came to be running.</summary>
public enum PageServerOutcome
{
    /// <summary>It was already up, and was left alone.</summary>
    AlreadyRunning,

    /// <summary>This start launched it.</summary>
    Started,
}

/// <param name="Outcome">Whether this start launched it or found it.</param>
/// <param name="Url">Where the page is being served.</param>
/// <param name="LogPath">Where its output is being written, when this start launched it.</param>
/// <param name="UntrackedReason">
/// Set when the launched process could not be tied to this one's lifetime, meaning it may outlive
/// the tool. Worth saying out loud rather than hiding, because the consequence lands later.
/// </param>
public sealed record PageServerResult(
    PageServerOutcome Outcome,
    string Url,
    string? LogPath = null,
    string? UntrackedReason = null);

/// <summary>What is happening at the board's address.</summary>
/// <remarks>
/// Three answers rather than two, because the advice differs. Something on its way up wants
/// waiting for; something that has gone wants restarting; nothing at all means this engine was
/// never asked to serve a board and is simply an engine.
/// </remarks>
public enum BoardState
{
    /// <summary>Nothing is serving the board and no start is under way.</summary>
    Absent,

    /// <summary>A start is under way; the board has not come up yet.</summary>
    Starting,

    /// <summary>The board is answering.</summary>
    Serving,
}

/// <param name="Url">Where the board is served.</param>
/// <param name="State">What is happening there at the moment of asking.</param>
public sealed record PageServerAddress(string Url, BoardState State);

public interface IPageServer
{
    Task<PageServerResult> EnsureRunningAsync(
        IProgress<string> say,
        CancellationToken cancellationToken = default);

    /// <summary>Where the board is, and what is happening there.</summary>
    /// <remarks>
    /// Asked by whatever is deciding whether to start this tool at all. The address is a setting
    /// its owner may change, so nothing outside the engine can work it out — which is the whole
    /// reason a running engine has to be able to say it.
    /// </remarks>
    Task<PageServerAddress> AddressAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Gets the browser-side dev server running, and does not return until it actually answers.
/// </summary>
/// <remarks>
/// <b>Why it checks first.</b> While the tool is being built the engine restarts constantly. If
/// each restart killed and relaunched the page server you would lose the browser state you were
/// looking at, for no reason. So an already-running server is reused, not replaced.
///
/// <b>Why it starts Node directly rather than through npm.</b> Running it through the package
/// manager puts an extra program in the middle, which owns the real one. Stopping the middle
/// program on Windows does not reliably stop what it started, which is how a dev server survives
/// its parent and holds the address. Starting Node itself means the process we hold is the process
/// that matters.
///
/// <b>Why it waits for an answer rather than for the port.</b> The address is claimed a moment
/// before anything is served. Opening a browser in that gap shows a failure page for a server that
/// was about to be fine.
/// </remarks>
public sealed class PageServer(
    IProcessRunner processes,
    IPageServerOutput output,
    PageServerStart starting,
    IOptions<StartupOptions> options) : IPageServer
{
    private readonly StartupOptions _options = options.Value;

    private const int RecentOutputLines = 40;

    public async Task<PageServerResult> EnsureRunningAsync(
        IProgress<string> say,
        CancellationToken cancellationToken = default)
    {
        // Held for the whole of this, including the parts that can take minutes on a fresh machine.
        // Anything asking meanwhile is told the board is on its way rather than missing, which is
        // the difference between being advised to wait and being advised to close the window.
        using var underWay = starting.Begin();

        var url = _options.PageUrl;

        if (await AddressProbe.AnswersAsync(url, cancellationToken))
        {
            say.Report($"The page server was already running at {url}, so it was left alone.");

            // Said into the output stream as well as the window, because the pane showing that
            // stream would otherwise sit empty for the whole session with no way to tell an
            // adopted page server from a broken one.
            output.Publish(
                $"The page server was already running at {url} when the engine started, so this " +
                "start did not launch it. Its output goes wherever you started it, not here.");

            return new PageServerResult(PageServerOutcome.AlreadyRunning, url);
        }

        var frontend = _options.FrontendPath ?? FindFrontendFolder();
        if (frontend is null)
        {
            throw new PageServerException(
                "Could not find the browser-side project. It should be the 'src/frontend' folder " +
                "of this repository. If the tool was moved away from its source, set Startup:FrontendPath.");
        }

        await EnsureDependenciesInstalledAsync(frontend, say, cancellationToken);

        var logPath = PrepareLogFile();
        var vite = StartVite(frontend, url, logPath);

        var untrackedReason = ChildProcessGroup.TryTrack(vite, out var reason) ? null : reason;

        say.Report($"Starting the page server. What it says is kept in {logPath}.");
        await WaitUntilAnsweringAsync(url, vite, cancellationToken);

        return new PageServerResult(PageServerOutcome.Started, url, logPath, untrackedReason);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Answers for the address this engine would use, whether or not this engine is the one that
    /// started what is serving there. That distinction matters to shutdown and to nothing else:
    /// somebody asking where to point a browser wants the address, not its parentage.
    /// </remarks>
    public async Task<PageServerAddress> AddressAsync(CancellationToken cancellationToken = default)
    {
        var url = _options.PageUrl;

        // Asked first, and believed over everything else. A board that answers is serving whoever
        // started it and whatever this engine thinks it is in the middle of doing.
        if (await AddressProbe.AnswersAsync(url, cancellationToken))
        {
            return new PageServerAddress(url, BoardState.Serving);
        }

        return new PageServerAddress(
            url,
            starting.UnderWay ? BoardState.Starting : BoardState.Absent);
    }

    /// <summary>Installs the browser-side dependencies when they are not there yet.</summary>
    /// <remarks>
    /// Only on a fresh checkout, and it takes minutes. Saying so first matters: silence for that
    /// long is indistinguishable from a hang, and the natural response to an apparent hang is to
    /// kill it halfway through, which leaves a half-installed folder that fails more confusingly.
    /// </remarks>
    private async Task EnsureDependenciesInstalledAsync(
        string frontend,
        IProgress<string> say,
        CancellationToken cancellationToken)
    {
        if (File.Exists(ViteEntryPoint(frontend)))
        {
            return;
        }

        say.Report("Installing the browser-side dependencies. First time only, and it takes a few minutes.");

        var npm = OperatingSystem.IsWindows() ? "npm.cmd" : "npm";

        ProcessResult result;
        try
        {
            result = await processes.RunAsync(
                new ProcessRequest
                {
                    FileName = npm,
                    Arguments = ["install"],
                    WorkingDirectory = frontend,
                    Timeout = TimeSpan.FromMinutes(15),
                },
                cancellationToken);
        }
        catch (ProcessRunException ex)
        {
            throw new PageServerException(
                $"Could not install the browser-side dependencies: {ex.Message}");
        }

        if (!result.Succeeded)
        {
            throw new PageServerException(
                "Installing the browser-side dependencies failed.",
                Tail(result.StandardError + result.StandardOutput));
        }

        if (!File.Exists(ViteEntryPoint(frontend)))
        {
            throw new PageServerException(
                "The browser-side dependencies installed, but the dev server is still not there. " +
                $"Expected it at {ViteEntryPoint(frontend)}.");
        }
    }

    private Process StartVite(string frontend, string url, string logPath)
    {
        var port = new Uri(url).Port;

        var startInfo = new ProcessStartInfo
        {
            FileName = "node",
            WorkingDirectory = frontend,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,

            // Stated, because the dev server decorates its output with symbols the console's
            // default code page turns into rubbish — in the log that is read precisely when
            // something has gone wrong.
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };

        // Asked for, because the dev server turns colour off the moment it notices it is not
        // talking to a screen — which is always true here, since the engine is reading it. Its
        // output goes on to a real terminal pane a moment later, where the colour is most of what
        // separates an address from a warning at a glance. Taken back out again for the kept file
        // and the shared-window fallback; see Record.
        //
        // The opposite instruction is cleared in the same breath. Whoever started this tool may
        // have asked their whole session for no colour, and inheriting both at once is not a
        // compromise: the child obeys the refusal, so nothing is gained, and complains about the
        // contradiction in two lines at the top of the pane, so something is lost. Deciding this
        // one child's colour means deciding it, not voting on it.
        startInfo.Environment.Remove("NO_COLOR");
        startInfo.Environment["FORCE_COLOR"] = "1";

        startInfo.ArgumentList.Add(ViteEntryPoint(frontend));
        startInfo.ArgumentList.Add("--port");
        startInfo.ArgumentList.Add(port.ToString());

        // Refuse to wander to another port. Left to itself the dev server picks the next free one
        // and reports success, and the tool then watches an address nothing is serving — while the
        // engine, which only trusts the agreed origin, rejects the calls that do arrive.
        startInfo.ArgumentList.Add("--strictPort");

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };

        var log = new StreamWriter(logPath, append: true) { AutoFlush = true };

        // Reported into the stream rather than simply ending it. Whoever is watching that pane is
        // attached for the life of the engine, and a page server that has died is something to be
        // told about — a display that merely goes quiet is indistinguishable from a quiet one.
        process.Exited += (_, _) =>
        {
            output.Publish($"The page server stopped, with exit code {process.ExitCode}.");
            log.Dispose();
        };

        process.OutputDataReceived += (_, e) => Record(log, e.Data);
        process.ErrorDataReceived += (_, e) => Record(log, e.Data);

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            log.Dispose();
            throw new PageServerException(
                $"Could not start the page server. Is Node installed and on PATH? ({ex.Message})");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        return process;
    }

    /// <summary>Sends one line of the dev server's output to each place that wants it.</summary>
    /// <remarks>
    /// Three destinations, and they do not all want the same thing. The live stream gets the line
    /// exactly as the dev server wrote it, colours and all, because a terminal renders those and
    /// they are most of what makes its output quick to read. The kept file and the shared-window
    /// fallback get it with the colour instructions taken out: in a file they are unreadable
    /// clutter around the words, and a plain console prints them rather than obeying them.
    /// </remarks>
    private void Record(TextWriter log, string? line)
    {
        if (line is null)
        {
            return;
        }

        output.Publish(line);

        var plain = TerminalColour.Strip(line);

        if (_options.EchoPageServer)
        {
            // Tagged, because this is the one arrangement where two sources share a window and
            // an untagged line leaves you guessing which half is in trouble.
            Console.Out.WriteLine($"page | {plain}");
        }

        try
        {
            log.WriteLine(plain);
        }
        catch (ObjectDisposedException)
        {
            // The process ended and closed the log between the check and the write. Losing a
            // trailing line of a dead process is not worth crashing a startup over.
        }
    }


    /// <summary>Waits for the page to answer, watching for the server dying while we wait.</summary>
    /// <remarks>
    /// Both endings matter. Waiting out the full timeout on a process that died in the first second
    /// is a minute and a half of silence followed by the wrong explanation.
    /// </remarks>
    private async Task WaitUntilAnsweringAsync(
        string url,
        Process vite,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + _options.ReadyTimeout;

        while (DateTimeOffset.UtcNow < deadline)
        {
            if (vite.HasExited)
            {
                throw new PageServerException(
                    $"The page server stopped on its own, with exit code {vite.ExitCode}.",
                    RecentOutput());
            }

            if (await AddressProbe.AnswersAsync(url, cancellationToken))
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
        }

        throw new PageServerException(
            $"The page server did not answer at {url} within " +
            $"{_options.ReadyTimeout.TotalSeconds:0} seconds.",
            RecentOutput());
    }

    /// <summary>The dev server's last words, for quoting when it would not start.</summary>
    /// <remarks>
    /// Stripped of colour, unlike the live stream: this ends up in the engine's own window and in
    /// the file that window is copied to, and neither is guaranteed to be something that renders
    /// colour rather than printing it.
    /// </remarks>
    private string? RecentOutput()
    {
        var recent = output.Recent(RecentOutputLines);

        return recent is null ? null : TerminalColour.Strip(recent);
    }

    private static string Tail(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(Environment.NewLine, lines.TakeLast(RecentOutputLines)).TrimEnd();
    }

    private static string ViteEntryPoint(string frontend) =>
        Path.Combine(frontend, "node_modules", "vite", "bin", "vite.js");

    /// <summary>Looks upward from the running program for the browser-side project.</summary>
    /// <remarks>
    /// Walking up rather than trusting the current directory, because the current directory
    /// depends on how the tool was started — a shortcut, a double-click, a terminal somewhere
    /// else — and a start that only works from one folder is a start that fails mysteriously.
    /// </remarks>
    private static string? FindFrontendFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);

        while (folder is not null)
        {
            var candidate = Path.Combine(folder.FullName, "src", "frontend");
            if (File.Exists(Path.Combine(candidate, "package.json")))
            {
                return candidate;
            }

            folder = folder.Parent;
        }

        return null;
    }

    /// <summary>Opens this session's entry in the page server's log.</summary>
    /// <remarks>
    /// <b>This file is no longer what anybody watches.</b> It was, once: a terminal pane followed
    /// it, which is why it is appended to rather than emptied — emptying a file underneath a reader
    /// stops it following, silently. The pane now reads the live stream instead, so that hazard is
    /// gone, and appending is kept for the reason it should have had all along: this is the copy
    /// you come back to afterwards, and yesterday's session is often the one you want. A dated
    /// banner separates them, and `start.cmd` moves the file aside once it gets large.
    /// </remarks>
    private static string PrepareLogFile()
    {
        LogFiles.EnsureFolderExists();

        var path = LogFiles.PageServer;

        File.AppendAllText(
            path,
            $"{Environment.NewLine}=== page server started " +
            $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} ==={Environment.NewLine}");

        return path;
    }
}
