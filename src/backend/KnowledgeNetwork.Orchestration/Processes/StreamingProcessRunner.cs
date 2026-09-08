using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Processes;

/// <summary>What to stream, where, and what to type at it.</summary>
/// <remarks>
/// Deliberately a separate shape from <see cref="ProcessRequest"/> rather than a superset of it.
/// The two runners differ in more than a flag: this one takes standard input and defaults to no
/// time limit, because the program on the other end is an agent that may work for an hour.
/// </remarks>
public sealed record StreamingProcessRequest
{
    /// <summary>The program to start. Resolved against PATH.</summary>
    public required string FileName { get; init; }

    /// <summary>
    /// Arguments passed individually rather than as one string, so quoting is the runtime's
    /// problem rather than ours.
    /// </summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>Where to run. Null means the current directory of this process.</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// Environment variables to set on top of the inherited environment. Used to force
    /// non-interactive behaviour out of tools that would otherwise block on a prompt.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>
    /// Written to the program's standard input, which is then closed whether or not anything was
    /// written.
    /// </summary>
    /// <remarks>
    /// Closing the stream is the point. A prompt passed this way needs no quoting and can carry
    /// newlines verbatim, but more importantly a closed input is what turns "nothing will ever be
    /// typed at this program" from a hope into a fact — a program waiting on input it will never
    /// receive gets an end-of-file instead of a run that hangs until someone notices.
    /// </remarks>
    public string? StandardInput { get; init; }

    /// <summary>
    /// How long to let the program run before killing its process tree. Null, the default, means
    /// no limit.
    /// </summary>
    /// <remarks>
    /// The collect runner defaults to sixty seconds because the commands it runs are questions.
    /// The default here is the opposite one on purpose: a wrong limit on a long agent run kills
    /// work that was going fine, and the caller is the only one who knows what "too long" means
    /// for the thing it launched.
    /// </remarks>
    public TimeSpan? Timeout { get; init; }
}

/// <summary>How a streamed program stopped.</summary>
public enum ProcessOutcome
{
    /// <summary>It ended by itself. <see cref="ProcessEnded.ExitCode"/> says how.</summary>
    Exited,

    /// <summary>It outlived <see cref="StreamingProcessRequest.Timeout"/> and its tree was killed.</summary>
    TimedOut,
}

/// <summary>Something a streamed program did, handed over while it is still running.</summary>
public abstract record ProcessEvent;

/// <summary>The program is running. Always the first event, and it arrives before any output.</summary>
public sealed record ProcessStarted(int ProcessId) : ProcessEvent;

/// <summary>
/// One complete line the program wrote to standard output, without its line ending.
/// </summary>
/// <remarks>
/// Not sealed: <c>JsonLines</c> next door replaces this with a subtype carrying the parsed
/// content, so a caller that only knows about lines still sees every line it would otherwise
/// have seen.
/// </remarks>
public record ProcessOutputLine(string Text) : ProcessEvent;

/// <summary>
/// One complete line the program wrote to standard error.
/// </summary>
/// <remarks>
/// Kept as its own kind rather than merged into the output sequence. For an agent the two mean
/// genuinely different things — standard output is the agent talking, standard error is the
/// program failing — and a reader that interleaved them would lose that distinction at exactly
/// the moment it matters.
/// </remarks>
public sealed record ProcessErrorLine(string Text) : ProcessEvent;

/// <summary>
/// The program stopped. Always the last event, and the only place the exit code appears.
/// </summary>
/// <param name="ExitCode">
/// What it exited with, or null when it was killed for outliving its time limit and never chose
/// an exit code of its own.
/// </param>
/// <param name="StandardError">Everything it wrote to standard error, trimmed and capped.</param>
public sealed record ProcessEnded(
    ProcessOutcome Outcome,
    int? ExitCode,
    string StandardError,
    TimeSpan Duration) : ProcessEvent
{
    public bool Succeeded => Outcome == ProcessOutcome.Exited && ExitCode == 0;
}

/// <summary>
/// Starts an external program and hands over what it writes, line by line, while it runs.
/// </summary>
/// <remarks>
/// This is the "stream" shape, and it is a separate interface from <see cref="IProcessRunner"/>
/// rather than another method on it, because the two have different lifetimes: one returns a
/// value, this one returns a subscription.
/// <para>
/// How a run can end, and where each ending shows up:
/// </para>
/// <list type="bullet">
///   <item>
///     <description>
///       <b>The program could not be started at all</b> — <see cref="ProcessRunException"/>,
///       thrown on the first read. There is no subscription to report anything into.
///     </description>
///   </item>
///   <item>
///     <description>
///       <b>The program ended, well or badly</b> — a final <see cref="ProcessEnded"/> carrying
///       the exit code. A non-zero exit is a result, not an exception; deciding whether it counts
///       as a failure is the caller's business.
///     </description>
///   </item>
///   <item>
///     <description>
///       <b>The program outlived its time limit</b> — its tree is killed and a final
///       <see cref="ProcessEnded"/> says <see cref="ProcessOutcome.TimedOut"/>. Not an exception:
///       by then the caller has already been handed hundreds of events it wants to keep, and
///       unwinding a stack is a poor way to say "and then it stopped".
///     </description>
///   </item>
///   <item>
///     <description>
///       <b>The caller cancelled</b> — <see cref="OperationCanceledException"/>, because the
///       caller asked for it and .NET callers expect that. The process tree is killed on the way
///       out. Abandoning the enumeration early does the same, without the exception.
///     </description>
///   </item>
/// </list>
/// </remarks>
public interface IStreamingProcessRunner
{
    /// <summary>
    /// Runs the program and yields what it writes as it writes it.
    /// </summary>
    /// <remarks>
    /// Nothing starts until the first read. Abandoning the sequence kills the process tree, so a
    /// caller that stops caring does not leave a program running.
    /// </remarks>
    IAsyncEnumerable<ProcessEvent> StreamAsync(
        StreamingProcessRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class StreamingProcessRunner(ILogger<StreamingProcessRunner> logger)
    : IStreamingProcessRunner
{
    /// <summary>
    /// How many events may sit between the program and its reader.
    /// </summary>
    /// <remarks>
    /// Bounded, and a full queue makes the writer wait rather than dropping events or growing
    /// without limit. A slow reader therefore slows the program down, which is the right way
    /// round: a fourteen-second agent run was measured at 42 KB across sixteen events, two of
    /// them over 12 KB on their own, so a run of any real length produces megabytes and an
    /// unbounded queue is a memory leak waiting for a long run.
    /// </remarks>
    private const int QueueCapacity = 1024;

    /// <summary>How much is pulled off a pipe at a time. Nothing depends on this size.</summary>
    private const int ReadBufferChars = 8192;

    /// <summary>
    /// How much standard error is kept for the closing event. Enough for a stack trace, bounded
    /// so a program that fails in a loop cannot fill memory.
    /// </summary>
    private const int MaxCapturedErrorChars = 16 * 1024;

    public async IAsyncEnumerable<ProcessEvent> StreamAsync(
        StreamingProcessRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var process = new Process { StartInfo = BuildStartInfo(request) };

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            throw new ProcessRunException(
                $"Could not start '{request.FileName}'. Is it installed and on PATH?", ex);
        }

        var processId = process.Id;
        var clock = Stopwatch.StartNew();

        var channel = Channel.CreateBounded<ProcessEvent>(
            new BoundedChannelOptions(QueueCapacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false,
            });

        // Cancelled when the caller cancels, and also when the caller walks away from the
        // sequence. Everything below hangs off it so nothing outlives the subscription.
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var capturedError = new StringBuilder();

        // Both pipes are read at once. A program that fills one while we wait on the other would
        // deadlock — the same reason the collect runner reads both concurrently.
        var readingOutput = PumpAsync(
            process.StandardOutput, channel.Writer, static text => new ProcessOutputLine(text),
            capture: null, lifetime.Token);

        var readingError = PumpAsync(
            process.StandardError, channel.Writer, static text => new ProcessErrorLine(text),
            capturedError, lifetime.Token);

        var writingInput = WriteStandardInputAsync(process, request.StandardInput, lifetime.Token);

        var finishing = FinishAsync(
            process, channel.Writer, readingOutput, readingError, writingInput,
            capturedError, clock, request, lifetime.Token);

        try
        {
            // Inside the cleanup, not before it. A caller is entitled to look at the first event
            // and decide it has seen enough, and if this sat outside, that caller would walk away
            // leaving the program running with nothing left that knew how to stop it.
            yield return new ProcessStarted(processId);

            await foreach (var next in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return next;
            }
        }
        finally
        {
            // Reached on every exit, including the caller abandoning the sequence half way. Stop
            // the readers, kill anything still running, and let the bookkeeping unwind before the
            // process handle goes away underneath it.
            await lifetime.CancelAsync();
            TryKill(process);

            try
            {
                await Task.WhenAll(readingOutput, readingError, writingInput, finishing);
            }
            catch (Exception ex)
            {
                logger.LogDebug(
                    ex,
                    "Tidying up after {FileName} raised, which is ordinary when a run is abandoned.",
                    request.FileName);
            }
        }
    }

    private static ProcessStartInfo BuildStartInfo(StreamingProcessRequest request)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = request.FileName,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,

            // No byte-order mark. A prompt is the first thing the program reads, and three
            // invisible bytes in front of it are three bytes it has to cope with.
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };

        foreach (var arg in request.Arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        if (request.WorkingDirectory is not null)
        {
            if (!Directory.Exists(request.WorkingDirectory))
            {
                throw new ProcessRunException(
                    $"Cannot run '{request.FileName}': the directory " +
                    $"'{request.WorkingDirectory}' does not exist.");
            }

            startInfo.WorkingDirectory = request.WorkingDirectory;
        }

        if (request.Environment is not null)
        {
            foreach (var (key, value) in request.Environment)
            {
                startInfo.Environment[key] = value;
            }
        }

        return startInfo;
    }

    /// <summary>
    /// Reads one pipe until it ends, cutting it into lines and posting each one.
    /// </summary>
    /// <remarks>
    /// <b>This does not read a line at a time, on purpose.</b> Line-at-a-time reading assumes one
    /// write from the program arrives as one read here, and nothing guarantees that: a large tool
    /// result can cross a buffer boundary, and a reader built on that assumption would hand on
    /// half an event at exactly the moment a run gets interesting. So bytes are accumulated and
    /// cut on newlines here, where the accumulation is visible and a half-line simply waits for
    /// its other half.
    /// <para>
    /// Whatever is left when the pipe closes is emitted as a final line even though it never got a
    /// newline, so a program killed mid-sentence still hands over what it managed to say.
    /// </para>
    /// </remarks>
    private static async Task PumpAsync(
        TextReader reader,
        ChannelWriter<ProcessEvent> writer,
        Func<string, ProcessEvent> asEvent,
        StringBuilder? capture,
        CancellationToken cancellationToken)
    {
        var buffer = new char[ReadBufferChars];
        var pending = new StringBuilder();

        try
        {
            while (true)
            {
                int count;

                try
                {
                    count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                {
                    // The pipe went away because the program did. Whatever is buffered is still
                    // worth handing over, so fall through rather than throwing.
                    break;
                }

                if (count == 0)
                {
                    break;
                }

                capture?.Append(
                    buffer, 0, Math.Min(count, Math.Max(0, MaxCapturedErrorChars - capture.Length)));

                var lineStart = 0;

                for (var i = 0; i < count; i++)
                {
                    if (buffer[i] != '\n')
                    {
                        continue;
                    }

                    pending.Append(buffer, lineStart, i - lineStart);
                    var line = pending.ToString();
                    pending.Clear();
                    lineStart = i + 1;

                    await EmitAsync(writer, asEvent, line, cancellationToken);
                }

                pending.Append(buffer, lineStart, count - lineStart);
            }

            if (pending.Length > 0)
            {
                await EmitAsync(writer, asEvent, pending.ToString(), cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // The subscription ended, so there is nobody left to hand the rest to.
        }
    }

    /// <summary>
    /// Posts one line, having stripped the carriage return Windows leaves on the end.
    /// </summary>
    /// <remarks>
    /// A line with nothing but whitespace on it is dropped. That is the one thing this reader
    /// throws away, and it is not an event by any reading — a blank line between two records
    /// carries no content that anything downstream could act on.
    /// </remarks>
    private static async ValueTask EmitAsync(
        ChannelWriter<ProcessEvent> writer,
        Func<string, ProcessEvent> asEvent,
        string line,
        CancellationToken cancellationToken)
    {
        if (line.EndsWith('\r'))
        {
            line = line[..^1];
        }

        if (line.Length == 0 || string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        await writer.WriteAsync(asEvent(line), cancellationToken);
    }

    /// <summary>
    /// Writes the prompt, then closes standard input whether or not there was one.
    /// </summary>
    private static async Task WriteStandardInputAsync(
        Process process,
        string? input,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!string.IsNullOrEmpty(input))
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken);
                await process.StandardInput.FlushAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (
            ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The program exited before reading its input, or the subscription ended. Its exit
            // code is the interesting part, not this.
        }
        finally
        {
            try
            {
                process.StandardInput.Close();
            }
            catch
            {
                // Already closed because the program is already gone.
            }
        }
    }

    /// <summary>
    /// Waits for the program, drains what it wrote on the way out, and posts the closing event.
    /// </summary>
    private async Task FinishAsync(
        Process process,
        ChannelWriter<ProcessEvent> writer,
        Task readingOutput,
        Task readingError,
        Task writingInput,
        StringBuilder capturedError,
        Stopwatch clock,
        StreamingProcessRequest request,
        CancellationToken lifetime)
    {
        try
        {
            var outcome = ProcessOutcome.Exited;

            if (request.Timeout is { } limit)
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
                deadline.CancelAfter(limit);

                try
                {
                    await process.WaitForExitAsync(deadline.Token);
                }
                catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
                {
                    // The limit passed rather than the caller giving up.
                    outcome = ProcessOutcome.TimedOut;
                    logger.LogWarning(
                        "{FileName} did not finish within {Seconds:0.#} seconds and was stopped.",
                        request.FileName, limit.TotalSeconds);

                    TryKill(process);
                    await process.WaitForExitAsync(CancellationToken.None);
                }
            }
            else
            {
                await process.WaitForExitAsync(lifetime);
            }

            // The program has gone, but output it wrote just before exiting is still in the pipes.
            // Waiting for the readers is what stops a run losing its last few events.
            await Task.WhenAll(readingOutput, readingError, writingInput);

            var ended = new ProcessEnded(
                outcome,
                outcome == ProcessOutcome.Exited ? process.ExitCode : null,
                capturedError.ToString().Trim(),
                clock.Elapsed);

            await writer.WriteAsync(ended, lifetime);
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException)
        {
            // The subscription ended before the program did, so there is nobody left to tell how
            // it stopped. Killing it is the caller's cleanup, not this method's.
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // The process died on its own between the check and the kill. Nothing to do.
        }
    }
}
