using KnowledgeNetwork.Orchestration.Processes;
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

public sealed class GhCliRunner(IProcessRunner processes, ILogger<GhCliRunner> logger) : IGhCliRunner
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    public async Task<string> RunAsync(
        IReadOnlyList<string> args,
        CancellationToken cancellationToken = default)
    {
        var request = new ProcessRequest
        {
            FileName = "gh",
            Arguments = args,
            Timeout = Timeout,
        };

        ProcessResult result;

        try
        {
            result = await processes.RunAsync(request, cancellationToken);
        }
        catch (ProcessRunException ex)
        {
            throw new GitHubCliException(ex.Message, ex);
        }

        if (!result.Succeeded)
        {
            logger.LogWarning(
                "gh exited with {ExitCode}: {Stderr}", result.ExitCode, result.StandardError.Trim());

            throw new GitHubCliException(
                $"The GitHub CLI exited with code {result.ExitCode}: {result.StandardError.Trim()}");
        }

        return result.StandardOutput;
    }
}
