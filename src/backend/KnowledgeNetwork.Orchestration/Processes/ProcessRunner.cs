using System.Diagnostics;
using System.Text;

namespace KnowledgeNetwork.Orchestration.Processes;

/// <summary>What to run, where, and for how long.</summary>
public sealed record ProcessRequest
{
    /// <summary>The program to start. Resolved against PATH.</summary>
    public required string FileName { get; init; }

    /// <summary>
    /// Arguments passed individually rather than as one string, so quoting is the runtime's
    /// problem rather than ours. A GraphQL document or a commit message can therefore be passed
    /// verbatim, newlines and all.
    /// </summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>Where to run. Null means the current directory of this process.</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>How long to wait before giving up and killing the process tree.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Environment variables to set on top of the inherited environment. Used to force
    /// non-interactive behaviour out of tools that would otherwise block on a prompt.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }
}

/// <summary>
/// What an external program did: how it ended, and what it wrote.
/// </summary>
/// <remarks>
/// A non-zero exit is a result, not an error. Deciding whether it counts as a failure is the
/// caller's business — <c>git diff --quiet</c> exits 1 to mean "there are changes", which is an
/// answer rather than a fault.
/// </remarks>
public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool Succeeded => ExitCode == 0;
}

/// <summary>Raised when a program could not be started at all, or did not finish in time.</summary>
public sealed class ProcessRunException(string message, Exception? inner = null)
    : Exception(message, inner);

/// <summary>
/// Starts an external program and hands back everything it wrote.
/// </summary>
/// <remarks>
/// This is the "collect" shape: run to completion, return the lot. It suits tools where what you
/// want is the answer — <c>gh</c> and <c>git</c>. It is deliberately the wrong shape for an
/// agent, where the point is seeing output while the program is still running; that streaming
/// shape is a separate interface, because the two have different lifetimes. One returns a value,
/// the other returns a subscription.
/// </remarks>
public interface IProcessRunner
{
    /// <summary>
    /// Runs the program and collects everything it wrote.
    /// </summary>
    /// <remarks>
    /// Either way of stopping ends the program: the request's own time limit kills the process
    /// tree and throws <see cref="ProcessRunException"/>, while a cancelled
    /// <paramref name="cancellationToken"/> kills it and lets
    /// <see cref="OperationCanceledException"/> reach the caller unchanged.
    /// </remarks>
    Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default);
}

public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(
        ProcessRequest request,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = ResolveBatchFile(request.FileName),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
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

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(request.Timeout);

        using var process = new Process { StartInfo = startInfo };

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            throw new ProcessRunException(
                $"Could not start '{request.FileName}'. Is it installed and on PATH?", ex);
        }

        // Both streams are read concurrently: a process that fills one pipe while we wait on the
        // other would deadlock.
        var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            throw new ProcessRunException(
                $"'{request.FileName}' did not finish within " +
                $"{request.Timeout.TotalSeconds:0} seconds.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            throw;
        }

        return new ProcessResult(process.ExitCode, await stdoutTask, await stderrTask);
    }

    /// <summary>
    /// The path to start for <paramref name="fileName"/>: a batch file is named in full, and
    /// everything else is left to the runtime to resolve.
    /// </summary>
    /// <remarks>
    /// Windows runs a <c>.cmd</c> or <c>.bat</c> through <c>cmd.exe</c>, and the runtime hands that
    /// shell the name it was given rather than the path it looked up. So inside the batch file
    /// <c>%0</c> is the bare name and <c>%~dp0</c> — the folder the script uses to find its own
    /// files — comes out as the working directory instead. npm is a batch file, and npm finds its
    /// own modules relative to <c>%~dp0</c>, so started by bare name in some other folder it goes
    /// looking under that folder and dies with <c>MODULE_NOT_FOUND</c>. Naming it in full is what
    /// makes <c>%~dp0</c> mean what the script expects. A real executable needs none of this: a bare
    /// <c>node</c> starts from any directory, so only batch files are touched.
    /// </remarks>
    private static string ResolveBatchFile(string fileName)
    {
        if (!OperatingSystem.IsWindows() || Path.IsPathRooted(fileName))
        {
            return fileName;
        }

        var extension = Path.GetExtension(fileName);

        if (!extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".bat", StringComparison.OrdinalIgnoreCase))
        {
            return fileName;
        }

        foreach (var directory in SearchPath())
        {
            var candidate = Path.Combine(directory, fileName);

            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        // Left as given, so the failure to start says what was looked for.
        return fileName;
    }

    private static IEnumerable<string> SearchPath() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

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
