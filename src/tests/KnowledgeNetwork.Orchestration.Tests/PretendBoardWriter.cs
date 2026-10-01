using KnowledgeNetwork.Orchestration.GitHub;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// A board writer that records the moves and archives it was asked for; <c>refuse</c> refuses
/// moves only.
/// </summary>
internal sealed class PretendBoardWriter(string? refuse = null) : IBoardStatusWriter
{
    public List<(string Item, string Status)> Moves { get; } = [];

    public List<string> Archived { get; } = [];

    public Task<bool> MoveAsync(
        string itemId,
        string statusName,
        CancellationToken cancellationToken = default)
    {
        Moves.Add((itemId, statusName));

        if (refuse is { } why)
        {
            throw new GitHubCliException(why);
        }

        return Task.FromResult(true);
    }

    public Task<bool> ArchiveAsync(string itemId, CancellationToken cancellationToken = default)
    {
        Archived.Add(itemId);

        return Task.FromResult(true);
    }
}
