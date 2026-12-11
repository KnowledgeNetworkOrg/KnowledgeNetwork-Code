using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.GitHub;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>One comment on an issue, and whether its writer is trusted on the repository.</summary>
public sealed record IssueComment(
    string Author, DateTimeOffset WrittenAt, string Body, bool IsTrusted);

/// <summary>An issue as an agent needs it: the words, not the card.</summary>
public sealed record IssueDetail(
    int Number,
    string Title,
    string Body,
    string Url,
    bool WrittenByTrustedWriter,
    IReadOnlyList<IssueComment> Comments,
    string Writer = "");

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
    IReadOnlyList<IssueCardComment> Comments)
{
    public string Title { get; init; } = "";

    public string State { get; init; } = "";

    public string Url { get; init; } = "";

    public IReadOnlyList<string> Labels { get; init; } = [];
}

/// <summary>
/// Reads the text of an issue.
/// </summary>
/// <remarks>
/// Separate from the board client on purpose. The board draws cards, and drawing a card never
/// needed the issue body or its comments, so the board query does not ask for them — fetching
/// bodies for a hundred cards to display none of them would be waste. This asks for one issue,
/// when a run is about to be pointed at it, a person opens its card, or an AI asks for it.
/// </remarks>
public interface IGitHubIssueReader
{
    /// <returns>The issue, or null if there is no such issue or it could not be read.</returns>
    Task<IssueDetail?> ReadAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default);

    /// <summary>The issue's text and the facts beside it, for a person opening its card or an AI
    /// asking for it.</summary>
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
    /// <summary>The card's text, its facts and its newest comments, for a person opening its card
    /// or an AI asking for it.
    /// Asked as <c>issueOrPullRequest</c> because a board card can be either. <c>last</c>, not
    /// <c>first</c>: with <c>first</c> a long thread's OLDEST comments would be the ones fetched,
    /// and shown as the latest three.</summary>
    private const string CardQuery = """
        query($owner: String!, $name: String!, $number: Int!) {
          repository(owner: $owner, name: $name) {
            issueOrPullRequest(number: $number) {
              ... on Issue {
                title
                state
                url
                labels(first: 20) { nodes { name } }
                body
                author { login }
                createdAt
                comments(last: 100) {
                  totalCount
                  nodes { id author { login } createdAt body }
                }
              }
              ... on PullRequest {
                title
                state
                url
                labels(first: 20) { nodes { name } }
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

    /// <summary>The card as a run reads it: its words, its writer, and its newest comments with
    /// each writer's standing on the repository. Asked as <c>issueOrPullRequest</c> for the same
    /// reason as <see cref="CardQuery"/>.</summary>
    private const string DetailQuery = """
        query($owner: String!, $name: String!, $number: Int!) {
          repository(owner: $owner, name: $name) {
            issueOrPullRequest(number: $number) {
              ... on Issue {
                number
                title
                body
                url
                author { login }
                authorAssociation
                comments(last: 100) {
                  pageInfo { hasPreviousPage startCursor }
                  nodes { author { login } authorAssociation createdAt body }
                }
              }
              ... on PullRequest {
                number
                title
                body
                url
                author { login }
                authorAssociation
                comments(last: 100) {
                  pageInfo { hasPreviousPage startCursor }
                  nodes { author { login } authorAssociation createdAt body }
                }
              }
            }
          }
        }
        """;

    /// <summary>An older page of comments, so a long thread's trusted comments are not hidden
    /// behind a hundred outside ones.</summary>
    private const string EarlierCommentsQuery = """
        query($owner: String!, $name: String!, $number: Int!, $before: String!) {
          repository(owner: $owner, name: $name) {
            issueOrPullRequest(number: $number) {
              ... on Issue {
                comments(last: 100, before: $before) {
                  pageInfo { hasPreviousPage startCursor }
                  nodes { author { login } authorAssociation createdAt body }
                }
              }
              ... on PullRequest {
                comments(last: 100, before: $before) {
                  pageInfo { hasPreviousPage startCursor }
                  nodes { author { login } authorAssociation createdAt body }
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
        var parts = repository.Split('/', 2);

        if (parts.Length != 2)
        {
            logger.LogWarning("Issue {Number} cannot be read: {Repository} is not owner/name", number, repository);

            return null;
        }

        var variables = new List<GraphQlVariable>
        {
            GraphQlVariable.Text("owner", parts[0]),
            GraphQlVariable.Text("name", parts[1]),
            GraphQlVariable.Number("number", number),
        };

        try
        {
            using var document = JsonDocument.Parse(
                await gh.GraphQlAsync(DetailQuery, variables, cancellationToken));

            if (!TryCard(document.RootElement, out var card))
            {
                return null;
            }

            var writtenByTrustedWriter = IsTrustedWriter(card);

            // Newest first, then each older page is put before it, so the thread reads oldest-first
            // and an outside run cannot hide an earlier trusted comment behind the hundred fetched.
            var comments = new List<IssueComment>(Comments(card));

            // An outside writer's card stops the run whatever its comments say. Reading no further
            // also means a later page failing cannot turn the answer into the title-alone fallback,
            // which runs as trusted.
            var (hasEarlier, cursor) = writtenByTrustedWriter ? PreviousPage(card) : (false, null);

            while (hasEarlier && cursor is { Length: > 0 })
            {
                using var earlier = JsonDocument.Parse(
                    await gh.GraphQlAsync(
                        EarlierCommentsQuery,
                        [.. variables, GraphQlVariable.Text("before", cursor)],
                        cancellationToken));

                if (!TryCard(earlier.RootElement, out var page))
                {
                    return null;
                }

                comments.InsertRange(0, Comments(page));

                (hasEarlier, cursor) = PreviousPage(page);
            }

            return new IssueDetail(
                card.GetProperty("number").GetInt32(),
                card.GetProperty("title").GetString() ?? "",
                card.GetProperty("body").GetString() ?? "",
                card.GetProperty("url").GetString() ?? "",
                writtenByTrustedWriter,
                comments,
                Author(card));
        }
        catch (GitHubCliException ex)
        {
            // A missing issue is not worth failing a run over: the card's title is still
            // something an agent can work from, and saying so is better than stopping.
            logger.LogWarning(ex, "Could not read issue {Number} in {Repository}", number, repository);

            return null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            logger.LogWarning(ex, "The GitHub CLI returned something unreadable for issue {Number}", number);

            return null;
        }
    }

    private static bool TryCard(JsonElement root, out JsonElement card)
    {
        card = default;

        return root.TryGetProperty("data", out var data)
            && data.ValueKind == JsonValueKind.Object
            && data.TryGetProperty("repository", out var repo)
            && repo.ValueKind == JsonValueKind.Object
            && repo.TryGetProperty("issueOrPullRequest", out card)
            && card.ValueKind == JsonValueKind.Object;
    }

    private static (bool HasEarlier, string? Cursor) PreviousPage(JsonElement card)
    {
        if (!card.TryGetProperty("comments", out var comments)
            || comments.ValueKind != JsonValueKind.Object
            || !comments.TryGetProperty("pageInfo", out var info)
            || info.ValueKind != JsonValueKind.Object
            || !info.TryGetProperty("hasPreviousPage", out var has)
            || has.ValueKind != JsonValueKind.True)
        {
            return (false, null);
        }

        var cursor = info.TryGetProperty("startCursor", out var start)
            && start.ValueKind == JsonValueKind.String
                ? start.GetString()
                : null;

        return (true, cursor);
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

        var json = await gh.GraphQlAsync(
            CardQuery,
            [
                GraphQlVariable.Text("owner", parts[0]),
                GraphQlVariable.Text("name", parts[1]),
                GraphQlVariable.Number("number", number),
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
                CardComments(card))
            {
                Title = Text(card, "title"),
                State = Text(card, "state"),
                Url = Text(card, "url"),
                Labels = CardLabels(card),
            };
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

    private static string Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static IReadOnlyList<string> CardLabels(JsonElement issue)
    {
        if (!issue.TryGetProperty("labels", out var labels)
            || labels.ValueKind != JsonValueKind.Object
            || !labels.TryGetProperty("nodes", out var nodes)
            || nodes.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return
        [
            .. nodes.EnumerateArray()
                .Where(node => node.ValueKind == JsonValueKind.Object)
                .Select(node => Text(node, "name"))
                .Where(name => name.Length > 0),
        ];
    }

    private static string Author(JsonElement root) =>
        root.TryGetProperty("author", out var author)
        && author.ValueKind == JsonValueKind.Object
        && author.TryGetProperty("login", out var login)
            ? login.GetString() ?? ""
            : "";

    private static IReadOnlyList<IssueComment> Comments(JsonElement card)
    {
        if (!card.TryGetProperty("comments", out var comments)
            || comments.ValueKind != JsonValueKind.Object
            || !comments.TryGetProperty("nodes", out var nodes)
            || nodes.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return
        [
            .. nodes.EnumerateArray().Select(comment => new IssueComment(
                comment.TryGetProperty("author", out var author)
                && author.ValueKind == JsonValueKind.Object
                && author.TryGetProperty("login", out var login)
                    ? login.GetString() ?? "someone"
                    : "someone",
                comment.TryGetProperty("createdAt", out var created)
                && created.TryGetDateTimeOffset(out var when)
                    ? when
                    : default,
                comment.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "",
                IsTrustedWriter(comment))),
        ];
    }

    /// <summary>A deleted account has no author left, and is an outside writer whatever its
    /// standing is reported as.</summary>
    private static bool IsTrustedWriter(JsonElement node) =>
        node.TryGetProperty("author", out var author)
        && author.ValueKind == JsonValueKind.Object
        && IsTrusted(Association(node));

    /// <summary>GitHub's standing for the writer: only these three may amend an agent's task.</summary>
    private static bool IsTrusted(string association) =>
        association is "OWNER" or "MEMBER" or "COLLABORATOR";

    private static string Association(JsonElement node) =>
        node.TryGetProperty("authorAssociation", out var association)
        && association.ValueKind == JsonValueKind.String
            ? association.GetString() ?? ""
            : "";
}
