using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.GitHub;

/// <summary>Raised when the GitHub CLI fails, times out, or returns something unparseable.</summary>
public sealed class GitHubCliException(string message, Exception? inner = null)
    : Exception(message, inner);

/// <summary>
/// Runs the GitHub CLI and hands back its standard output.
/// </summary>
/// <remarks>
/// We shell out to <c>gh</c> rather than calling GitHub's HTTP API directly because the machine
/// is already authenticated, the token already carries the scopes we need, and project boards are
/// only reachable over GraphQL — all of which <c>gh</c> handles for free. This interface exists so
/// that trade can be reversed later without touching anything above it.
/// </remarks>
public interface IGhCliRunner
{
    /// <param name="args">
    /// Arguments passed individually rather than as one string, so that quoting is handled by the
    /// runtime. A GraphQL document can therefore be passed verbatim, newlines and all.
    /// </param>
    Task<string> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken = default);
}

public sealed class GhCliRunner(ILogger<GhCliRunner> logger) : IGhCliRunner
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    public async Task<string> RunAsync(
        IReadOnlyList<string> args,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "gh",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        using var process = new Process { StartInfo = startInfo };

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            throw new GitHubCliException(
                "Could not start the GitHub CLI. Is 'gh' installed and on PATH?", ex);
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
            throw new GitHubCliException(
                $"The GitHub CLI did not finish within {Timeout.TotalSeconds:0} seconds.");
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (process.ExitCode != 0)
        {
            logger.LogWarning(
                "gh exited with {ExitCode}: {Stderr}", process.ExitCode, stderr.Trim());

            throw new GitHubCliException(
                $"The GitHub CLI exited with code {process.ExitCode}: {stderr.Trim()}");
        }

        return stdout;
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
