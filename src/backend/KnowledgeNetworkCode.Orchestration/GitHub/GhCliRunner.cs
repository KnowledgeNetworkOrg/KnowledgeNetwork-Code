using System.Text.Json;
using System.Text.RegularExpressions;
using KnowledgeNetworkCode.Orchestration.Processes;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.GitHub;

/// <summary>Raised when the GitHub CLI fails, times out, or returns something unparseable.</summary>
public sealed class GitHubCliException(
    string message,
    Exception? inner = null,
    bool notFound = false,
    IReadOnlyList<string>? notFoundIds = null)
    : Exception(message, inner)
{
    /// <summary>
    /// True when GitHub answered that a node the query named does not exist, such as a deleted
    /// item, rather than failing to answer at all.
    /// </summary>
    public bool NotFound { get; } = notFound;

    /// <summary>The ids GitHub said it could not find, when its sentence names them.</summary>
    /// <remarks>
    /// What tells apart the nodes of a mutation that names several: GitHub's error carries the
    /// mutation's path for each of its inputs, and only the sentence says which id it was.
    /// </remarks>
    public IReadOnlyList<string> NotFoundIds { get; } = notFoundIds ?? [];
}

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

public sealed partial class GhCliRunner(IProcessRunner processes, ILogger<GhCliRunner> logger) : IGhCliRunner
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

            var notFound = ReadNotFoundErrors(result.StandardOutput);

            throw new GitHubCliException(
                $"The GitHub CLI exited with code {result.ExitCode}: {result.StandardError.Trim()}",
                notFound: notFound is not null,
                notFoundIds: notFound);
        }

        return result.StandardOutput;
    }

    /// <summary>
    /// The ids named by the <c>NOT_FOUND</c> errors in a failed <c>gh api graphql</c>'s answer, or
    /// null when it has none.
    /// </summary>
    /// <remarks>
    /// Read from the answer rather than the sentence: gh exits 1 on any GraphQL error, prints the
    /// whole answer to standard output, and puts only the error's message on standard error.
    /// </remarks>
    private static IReadOnlyList<string>? ReadNotFoundErrors(string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output);

            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("errors", out var errors)
                || errors.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var notFound = errors.EnumerateArray()
                .Where(error => error.ValueKind == JsonValueKind.Object
                                && error.TryGetProperty("type", out var type)
                                && type.ValueKind == JsonValueKind.String
                                && type.GetString() == "NOT_FOUND")
                .ToList();

            if (notFound.Count == 0)
            {
                return null;
            }

            // GitHub says "Could not resolve to a node with the global id of 'PVTI_...'".
            return
            [
                .. notFound
                    .Select(error => error.TryGetProperty("message", out var message)
                                     && message.ValueKind == JsonValueKind.String
                        ? message.GetString() ?? ""
                        : "")
                    .SelectMany(message => QuotedId().Matches(message).Select(match => match.Groups[1].Value)),
            ];
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [GeneratedRegex("'([^']+)'")]
    private static partial Regex QuotedId();
}
