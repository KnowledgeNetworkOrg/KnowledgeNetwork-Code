using KnowledgeNetwork.Orchestration.GitHub;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>A board writer that records the moves it was asked for, or refuses them all.</summary>
internal sealed class PretendBoardWriter(string? refuse = null) : IBoardStatusWriter
{
    public List<(string Item, string Status)> Moves { get; } = [];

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
}
