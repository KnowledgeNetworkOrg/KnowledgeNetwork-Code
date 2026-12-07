using System.Security.Cryptography;
using System.Text;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Agents;

/// <summary>
/// A card turned into something an agent can act on.
/// </summary>
/// <remarks>
/// <b>This is the piece that most decides whether results are any good, and the hardest to get
/// right before watching real runs.</b> So it is deliberately thin: the card's own words, its
/// comments, and nothing about the repository's conventions. Everything a person is tempted to
/// add here is a guess until there are real runs to compare it against.
/// </remarks>
public sealed record TaskBrief
{
    /// <summary>The repository as <c>owner/name</c>.</summary>
    public required string Repository { get; init; }

    public int? CardNumber { get; init; }

    public required string Title { get; init; }

    public string? Url { get; init; }

    /// <summary>
    /// The card's title and text as one piece, the form the locked-file rules read it in: the
    /// walk, Land and the draft pull request all take it from here so they cannot disagree.
    /// </summary>
    public string CardText => $"{Title}\n{Body}";

    /// <summary>The issue's text. Empty for a card with no issue behind it.</summary>
    public string Body { get; init; } = "";

    /// <summary>The login of the person who opened the issue; null for a draft card and when the
    /// issue could not be read.</summary>
    public string? CardWriter { get; init; }

    /// <summary>
    /// The card's version: the SHA-256 of <see cref="CardText"/>, in lower-case hexadecimal. Computed
    /// rather than stored, so it cannot differ from the text an agent is handed.
    /// </summary>
    public string CardVersion =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(CardText))).ToLowerInvariant();

    /// <summary>Whether GitHub reports the card's writer as trusted on the repository. A draft has
    /// no writer but the owner, so it is trusted.</summary>
    public bool WrittenByTrustedWriter { get; init; } = true;

    /// <summary>How many comments were left out because their writer is outside the repository.</summary>
    public int OutsideCommentsNotShown { get; init; }

    public IReadOnlyList<IssueComment> Comments { get; init; } = [];
}

/// <summary>Turns a run's card into a brief, fetching the issue's words if there are any.</summary>
public interface ITaskBriefBuilder
{
    Task<TaskBrief> BuildAsync(Run run, CancellationToken cancellationToken = default);
}

public sealed class TaskBriefBuilder(IGitHubIssueReader issues) : ITaskBriefBuilder
{
    public async Task<TaskBrief> BuildAsync(Run run, CancellationToken cancellationToken = default)
    {
        var brief = new TaskBrief
        {
            Repository = run.Repository,
            CardNumber = run.CardNumber,
            Title = run.CardTitle,
            Url = run.CardUrl,
        };

        if (run.CardNumber is not { } number)
        {
            // A draft card has no issue behind it, so its title is all there is. That is thin but
            // it is not nothing, and refusing to run would be worse.
            return brief;
        }

        var issue = await issues.ReadAsync(run.Repository, number, cancellationToken);

        return issue is null
            ? brief
            : brief with
            {
                Title = issue.Title.Length > 0 ? issue.Title : brief.Title,
                Url = issue.Url.Length > 0 ? issue.Url : brief.Url,
                Body = issue.Body,
                CardWriter = issue.Writer,
                WrittenByTrustedWriter = issue.WrittenByTrustedWriter,
                OutsideCommentsNotShown = issue.Comments.Count(comment => !comment.IsTrusted),
                Comments =
                [
                    .. issue.Comments.Where(comment =>
                        comment.IsTrusted && !DiscardedRunNote.IsDiscardedRunNote(comment.Body)),
                ],
            };
    }
}

