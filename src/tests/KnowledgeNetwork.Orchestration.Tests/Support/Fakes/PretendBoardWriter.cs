using KnowledgeNetwork.Orchestration.GitHub;

namespace KnowledgeNetwork.Orchestration.Tests.Support.Fakes;

/// <summary>
/// A board writer that records the moves and archives it was asked for; <c>refuse</c> refuses
/// moves only. A person's drops and issue commands are accepted unrecorded, as no run makes them.
/// </summary>
internal sealed class PretendBoardWriter(string? refuse = null) : IBoardStatusWriter
{
    public List<(string Item, string Status)> Moves { get; } = [];

    public List<string> Archived { get; } = [];

    public Task<bool> MoveAsync(
        string itemId,
        string statusName,
        CancellationToken cancellationToken = default,
        string? projectId = null)
    {
        Moves.Add((itemId, statusName));

        if (refuse is { } why)
        {
            throw new GitHubCliException(why);
        }

        return Task.FromResult(true);
    }

    public Task<bool> MoveAsync(
        string itemId,
        string? statusName,
        string? afterItemId,
        CancellationToken cancellationToken = default,
        string? projectId = null) =>
        Task.FromResult(true);

    public Task<bool> ArchiveAsync(
        string itemId,
        CancellationToken cancellationToken = default,
        string? projectId = null)
    {
        Archived.Add(itemId);

        return Task.FromResult(true);
    }

    public Task<bool> CloseIssueAsync(
        string itemId,
        CancellationToken cancellationToken = default,
        string? projectId = null) =>
        Task.FromResult(true);

    public Task<bool> ReopenIssueAsync(
        string itemId,
        CancellationToken cancellationToken = default,
        string? projectId = null) =>
        Task.FromResult(true);
}
