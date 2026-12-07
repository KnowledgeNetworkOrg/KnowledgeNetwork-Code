using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.GitHub;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;

/// <summary>
/// Reads a card's run block out of its pull request's description, for a computer that has no
/// record of the run.
/// </summary>
public interface IPullRequestRunReader
{
    /// <returns>The block, or null when the card has no pull request, or its description carries none.</returns>
    /// <exception cref="GitHubCliException">GitHub could not be asked, or answered unreadably.</exception>
    Task<RunBlock?> ReadAsync(
        string repository,
        int cardNumber,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Resolves the pull request a card ended as, reads its description, and keeps the block it found.
/// </summary>
/// <remarks>
/// Only a merged pull request's answer is kept: its description no longer changes (<c>ADR-011</c>),
/// while an open one's is rebuilt after every step.
/// </remarks>
public sealed class PullRequestRunReader(IGhCliRunner gh, ILogger<PullRequestRunReader> logger)
    : IPullRequestRunReader
{
    /// <summary>
    /// The card as an issue or a pull request, with the pull requests that closed it. Asked of
    /// GraphQL rather than <c>gh issue view</c> because the CLI's own query carries no state and
    /// leaves merged pull requests out, and a merged one is the run's.
    /// </summary>
    private const string CardQuery = """
        query($owner: String!, $name: String!, $number: Int!) {
          repository(owner: $owner, name: $name) {
            issueOrPullRequest(number: $number) {
              __typename
              ... on PullRequest { number state }
              ... on Issue {
                closedByPullRequestsReferences(first: 10, includeClosedPrs: true) {
                  nodes { number state }
                }
              }
            }
          }
        }
        """;

    private readonly ConcurrentDictionary<string, RunBlock?> _merged = new();

    public async Task<RunBlock?> ReadAsync(
        string repository,
        int cardNumber,
        CancellationToken cancellationToken = default)
    {
        var key = string.Create(CultureInfo.InvariantCulture, $"{repository}#{cardNumber}");

        if (_merged.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (await PullRequestOfAsync(repository, cardNumber, cancellationToken) is not { } pullRequest)
        {
            return null;
        }

        var (number, merged) = pullRequest;

        var json = await gh.RunAsync(
            [
                "pr", "view", number.ToString(CultureInfo.InvariantCulture),
                "--repo", repository,
                "--json", "body",
            ],
            cancellationToken);

        var block = RunBlockReader.Read(BodyOf(json, number)) is { } read ? read with { PullRequest = number } : null;

        logger.LogInformation(
            "Read the run block of pull request #{Number} on {Repository}: {Found}",
            number, repository, block is not null);

        if (merged)
        {
            _merged[key] = block;
        }

        return block;
    }

    /// <summary>
    /// The pull request a card ended as and whether it merged, or null when it has none.
    /// </summary>
    /// <remarks>
    /// A card that is itself a pull request is its own; an issue names the pull requests that
    /// closed it, and a merged one is the run's.
    /// </remarks>
    private async Task<(int Number, bool Merged)?> PullRequestOfAsync(
        string repository,
        int cardNumber,
        CancellationToken cancellationToken)
    {
        var parts = repository.Split('/', 2);

        if (parts.Length != 2)
        {
            return null;
        }

        var json = await gh.RunAsync(
            [
                "api", "graphql",
                "-f", $"owner={parts[0]}",
                "-f", $"name={parts[1]}",
                "-F", $"number={cardNumber}",
                "-f", $"query={CardQuery}",
            ],
            cancellationToken);

        try
        {
            using var document = JsonDocument.Parse(json);

            if (!document.RootElement.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("repository", out var repo)
                || repo.ValueKind != JsonValueKind.Object
                || !repo.TryGetProperty("issueOrPullRequest", out var card)
                || card.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (card.TryGetProperty("__typename", out var type) && type.GetString() == "PullRequest")
            {
                return PullRequestIn(card);
            }

            if (!card.TryGetProperty("closedByPullRequestsReferences", out var references)
                || references.ValueKind != JsonValueKind.Object
                || !references.TryGetProperty("nodes", out var nodes)
                || nodes.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            (int Number, bool Merged)? first = null;
            (int Number, bool Merged)? merged = null;

            foreach (var reference in nodes.EnumerateArray())
            {
                if (PullRequestIn(reference) is not { } pullRequest)
                {
                    continue;
                }

                // Of several merged, the last listed, as the reader always took.
                if (pullRequest.Merged)
                {
                    merged = pullRequest;
                }

                first ??= pullRequest;
            }

            return merged ?? first;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new GitHubCliException(
                $"The GitHub CLI did not say which pull request card #{cardNumber} ended as.", ex);
        }
    }

    private static (int Number, bool Merged)? PullRequestIn(JsonElement pullRequest)
    {
        if (pullRequest.ValueKind != JsonValueKind.Object
            || !pullRequest.TryGetProperty("number", out var number)
            || number.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        var merged = pullRequest.TryGetProperty("state", out var state)
            && state.ValueKind == JsonValueKind.String
            && state.GetString() == "MERGED";

        return (number.GetInt32(), merged);
    }

    private static string BodyOf(string json, int number)
    {
        try
        {
            using var document = JsonDocument.Parse(json);

            return document.RootElement.TryGetProperty("body", out var body)
                && body.ValueKind == JsonValueKind.String
                ? body.GetString() ?? ""
                : "";
        }
        catch (JsonException ex)
        {
            throw new GitHubCliException(
                $"The GitHub CLI did not say the body of pull request #{number}.", ex);
        }
    }
}
