using System.Text.Json;
using KnowledgeNetwork.Orchestration.GitHub;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Agents;

/// <summary>One comment on an issue.</summary>
public sealed record IssueComment(string Author, DateTimeOffset WrittenAt, string Body);

/// <summary>An issue as an agent needs it: the words, not the card.</summary>
public sealed record IssueDetail(
    int Number,
    string Title,
    string Body,
    string Url,
    IReadOnlyList<IssueComment> Comments);

/// <summary>One comment on an issue, as the popup draws it: the node's id, the author's login (null
/// for a deleted account), when it was written, and its unrendered markdown.</summary>
public sealed record IssueCardComment(string Id, string? By, DateTimeOffset At, string Body);

/// <summary>An issue as the opened card needs it: the text, its comments, and what GitHub says about it.</summary>
/// <remarks>The newest comments are carried, oldest first, so the popup can draw the thread. Only the
/// last hundred are asked for; <see cref="CommentCount"/> is GitHub's total, which may be larger.</remarks>
public sealed record IssueCardDetail(
    string Body,
    string Author,
    DateTimeOffset CreatedAt,
    int CommentCount,
    IReadOnlyList<IssueCardComment> Comments);

/// <summary>
/// Reads the text of an issue.
/// </summary>
/// <remarks>
/// Separate from the board client on purpose. The board draws cards, and drawing a card never
/// needed the issue body or its comments, so the board query does not ask for them — fetching
/// bodies for a hundred cards to display none of them would be waste. This asks for one issue,
/// when a run is about to be pointed at it or a person opens its card.
/// </remarks>
public interface IGitHubIssueReader
{
    /// <returns>The issue, or null if there is no such issue or it could not be read.</returns>
    Task<IssueDetail?> ReadAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default);

    /// <summary>The issue's text and the facts beside it, for a person opening its card.</summary>
    /// <exception cref="GitHubCliException">
    /// GitHub could not be asked, has no such issue, or answered with something unreadable: the
    /// person is told why, where a run would carry on without the text.
    /// </exception>
    Task<IssueCardDetail> ReadCardAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default);
}

public sealed class GitHubIssueReader(IGhCliRunner gh, ILogger<GitHubIssueReader> logger)
    : IGitHubIssueReader
{
    /// <summary>The card's text and its newest comments, for a person opening its card. Asked as
    /// <c>issueOrPullRequest</c> because a board card can be either. <c>last</c>, not <c>first</c>:
    /// with <c>first</c> a long thread's OLDEST comments would be the ones fetched, and shown as the
    /// latest three.</summary>
    private const string CardQuery = """
        query($owner: String!, $name: String!, $number: Int!) {
          repository(owner: $owner, name: $name) {
            issueOrPullRequest(number: $number) {
              ... on Issue {
                body
                author { login }
                createdAt
                comments(last: 100) {
                  totalCount
                  nodes { id author { login } createdAt body }
                }
              }
              ... on PullRequest {
                body
                author { login }
                createdAt
                comments(last: 100) {
                  totalCount
                  nodes { id author { login } createdAt body }
                }
              }
            }
          }
        }
        """;

    public async Task<IssueDetail?> ReadAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default)
    {
        string json;

        try
        {
            json = await gh.RunAsync(
                [
                    "issue", "view", number.ToString(),
                    "--repo", repository,
                    "--json", "number,title,body,url,comments",
                ],
                cancellationToken);
        }
        catch (GitHubCliException ex)
        {
            // A missing issue is not worth failing a run over: the card's title is still
            // something an agent can work from, and saying so is better than stopping.
            logger.LogWarning(ex, "Could not read issue {Number} in {Repository}", number, repository);

            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            return new IssueDetail(
                root.GetProperty("number").GetInt32(),
                root.GetProperty("title").GetString() ?? "",
                root.GetProperty("body").GetString() ?? "",
                root.GetProperty("url").GetString() ?? "",
                Comments(root));
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "The GitHub CLI returned something unreadable for issue {Number}", number);

            return null;
        }
    }

    public async Task<IssueCardDetail> ReadCardAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default)
    {
        var parts = repository.Split('/', 2);

        if (parts.Length != 2)
        {
            throw new GitHubCliException($"GitHub has no issue #{number}: {repository} is not owner/name.");
        }

        var json = await gh.RunAsync(
            [
                "api", "graphql",
                "-f", $"owner={parts[0]}",
                "-f", $"name={parts[1]}",
                "-F", $"number={number}",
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
                throw new GitHubCliException($"GitHub has no card #{number} in {repository}.");
            }

            return new IssueCardDetail(
                card.GetProperty("body").GetString() ?? "",
                Author(card),
                card.GetProperty("createdAt").GetDateTimeOffset(),
                CardCommentCount(card),
                CardComments(card));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new GitHubCliException($"The GitHub CLI returned something unreadable for issue #{number}.", ex);
        }
    }

    private static int CardCommentCount(JsonElement issue) =>
        issue.TryGetProperty("comments", out var comments)
        && comments.ValueKind == JsonValueKind.Object
        && comments.TryGetProperty("totalCount", out var total)
        && total.ValueKind == JsonValueKind.Number
            ? total.GetInt32()
            : 0;

    private static IReadOnlyList<IssueCardComment> CardComments(JsonElement issue)
    {
        if (!issue.TryGetProperty("comments", out var comments)
            || comments.ValueKind != JsonValueKind.Object
            || !comments.TryGetProperty("nodes", out var nodes)
            || nodes.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return
        [
            .. nodes.EnumerateArray().Select(node => new IssueCardComment(
                node.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                    ? id.GetString() ?? ""
                    : "",
                node.TryGetProperty("author", out var author)
                && author.ValueKind == JsonValueKind.Object
                && author.TryGetProperty("login", out var login)
                    ? login.GetString()
                    : null,
                node.GetProperty("createdAt").GetDateTimeOffset(),
                node.GetProperty("body").GetString() ?? "")),
        ];
    }

    private static string Author(JsonElement root) =>
        root.TryGetProperty("author", out var author)
        && author.ValueKind == JsonValueKind.Object
        && author.TryGetProperty("login", out var login)
            ? login.GetString() ?? ""
            : "";

    private static IReadOnlyList<IssueComment> Comments(JsonElement root)
    {
        if (!root.TryGetProperty("comments", out var comments) || comments.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return
        [
            .. comments.EnumerateArray().Select(comment => new IssueComment(
                comment.TryGetProperty("author", out var author)
                && author.TryGetProperty("login", out var login)
                    ? login.GetString() ?? "someone"
                    : "someone",
                comment.TryGetProperty("createdAt", out var created)
                && created.TryGetDateTimeOffset(out var when)
                    ? when
                    : default,
                comment.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "")),
        ];
    }
}
