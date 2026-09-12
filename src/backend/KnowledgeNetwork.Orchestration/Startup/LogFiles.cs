namespace KnowledgeNetwork.Orchestration.Startup;

/// <summary>Where each half's output is kept, so it outlives the window that showed it.</summary>
/// <remarks>
/// <b>These are the tool's own health, not a record of your runs.</b> What an agent said and did
/// is a different thing with its own decisions — streamed to the browser, committed to the run's
/// own branch, and stored per `ADR-002-remembering-runs.md`. Nothing here touches that. These two
/// files answer "why did the tool itself misbehave", which is a question you can only ask after
/// the fact, once the window has gone.
///
/// <b>Neither of these is what anything watches.</b> The page server's half is shown live over a
/// connection to the engine — see <see cref="PageServerOutput"/> — and the engine's half is the
/// window itself. That matters because it used to be otherwise: a terminal pane followed the page
/// server's file, which meant it opened showing every session the file had ever held. Files are
/// now only ever read after the fact, which is the one job they are good at.
///
/// <b>Trimming still happens before the session starts, never during it</b>, and this code still
/// only appends. The hazard that forced that — a file rotated underneath a live reader stops being
/// followed, silently — is gone, but the arrangement is worth keeping on its own merit: one file
/// per kind, with yesterday still in it, moved aside by `start.cmd` only once it gets large.
/// </remarks>
public static class LogFiles
{
    /// <summary>Beside the settings and the working copies, because it is the same kind of thing.</summary>
    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KnowledgeNetwork-Code",
        "logs");

    /// <summary>Everything the engine's own pane showed.</summary>
    public static string Engine => Path.Combine(Folder, "engine.log");

    /// <summary>Everything the page server said, kept for reading back afterwards.</summary>
    public static string PageServer => Path.Combine(Folder, "page-server.log");

    public static void EnsureFolderExists() => Directory.CreateDirectory(Folder);
}

/// <summary>
/// Sends everything printed to the window to a file as well.
/// </summary>
/// <remarks>
/// Deliberately a copy of the <em>window</em> rather than a second, tidier log of its own. What you
/// want when reading this file afterwards is exactly what you would have seen had you been
/// watching, in the same order — including this start's own narration, which a logging framework
/// would not carry because it was never a log entry.
///
/// It must be installed before the host is built, because the console logger takes hold of the
/// output stream when it is constructed and would otherwise keep writing past this.
/// </remarks>
public sealed class ConsoleTee : IDisposable
{
    private readonly TextWriter _previous;
    private readonly StreamWriter _file;

    private ConsoleTee(TextWriter previous, StreamWriter file)
    {
        _previous = previous;
        _file = file;
    }

    /// <summary>Starts copying the window's output to a file, or returns null if it cannot.</summary>
    /// <remarks>
    /// Failing to open the file is not a reason to refuse to start the tool. Losing the ability to
    /// read the logs later is a much smaller harm than not running at all, so it is reported and
    /// stepped over.
    /// </remarks>
    public static ConsoleTee? Start(string path, out string? failure)
    {
        try
        {
            LogFiles.EnsureFolderExists();

            // Appended, never truncated: something may already be following this file, and the
            // previous session's tail is often the reason you are reading it at all.
            var file = new StreamWriter(path, append: true) { AutoFlush = true };

            var previous = Console.Out;
            var tee = new ConsoleTee(previous, file);

            file.WriteLine();
            file.WriteLine($"=== started {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} ===");

            // Synchronised because the console is written from every thread the tool has, and two
            // half-written lines interleaved is worse than no file at all.
            Console.SetOut(TextWriter.Synchronized(new Fork(previous, file)));

            failure = null;
            return tee;
        }
        catch (Exception ex)
        {
            failure = ex.Message;
            return null;
        }
    }

    public void Dispose()
    {
        Console.SetOut(_previous);
        _file.Dispose();
    }

    /// <summary>Writes every character to both places.</summary>
    private sealed class Fork(TextWriter console, TextWriter file) : TextWriter
    {
        public override System.Text.Encoding Encoding => console.Encoding;

        public override void Write(char value)
        {
            console.Write(value);
            TryFile(() => file.Write(value));
        }

        public override void Write(string? value)
        {
            console.Write(value);
            TryFile(() => file.Write(value));
        }

        public override void WriteLine(string? value)
        {
            console.WriteLine(value);
            TryFile(() => file.WriteLine(value));
        }

        public override void Flush()
        {
            console.Flush();
            TryFile(file.Flush);
        }

        /// <summary>The window always wins; the copy is allowed to fail quietly.</summary>
        /// <remarks>
        /// A disk that filled up, or a file locked by something else, must not take the running
        /// tool down with it. What is on screen is the thing being used.
        /// </remarks>
        private static void TryFile(Action write)
        {
            try
            {
                write();
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }
}
