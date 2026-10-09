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

/// <summary>An issue as the popup's side column needs it: the text, and what GitHub says about it.</summary>
/// <remarks>The comments' words are never carried: only how many there are and who spoke last, and when.</remarks>
public sealed record IssueCardDetail(
    string Body,
    string Author,
    DateTimeOffset CreatedAt,
    int CommentCount,
    string? LatestCommentBy,
    DateTimeOffset? LatestCommentWhen);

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
        var json = await gh.RunAsync(
            ["issue", "view", number.ToString(), "--repo", repository, "--json", "body,author,createdAt,comments"],
            cancellationToken);

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var comments = Comments(root);
            var latest = comments.OrderByDescending(comment => comment.WrittenAt).FirstOrDefault();

            return new IssueCardDetail(
                root.GetProperty("body").GetString() ?? "",
                Author(root),
                root.GetProperty("createdAt").GetDateTimeOffset(),
                comments.Count,
                latest?.Author,
                latest?.WrittenAt);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new GitHubCliException($"The GitHub CLI returned something unreadable for issue #{number}.", ex);
        }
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
