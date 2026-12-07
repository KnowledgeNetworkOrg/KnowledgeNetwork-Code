using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Board;

namespace KnowledgeNetworkCode.Orchestration.GitHub;

/// <summary>A card's project: its node id and the board's owner and number.</summary>
public sealed record CardBoard(string ProjectId, string Owner, int Number);

/// <summary>
/// Finds the project board a card is on, so the reporter and the run start do not each carry a
/// copy of the lookup.
/// </summary>
public sealed class CardBoards(IBoardStatusWriter board, IGitHubBoardClient boardClient)
{
    /// <summary>
    /// The owner and number of each project met, by node id. A project never changes owner or
    /// number, so only a successful read is kept.
    /// </summary>
    private readonly ConcurrentDictionary<string, ProjectLocation> _locations = new();

    /// <summary>The card's project and board, or null when GitHub has no such card.</summary>
    public async Task<CardBoard?> OfAsync(string itemId, CancellationToken cancellationToken = default)
    {
        if (await board.ProjectOfAsync(itemId, cancellationToken) is not { } projectId)
        {
            return null;
        }

        var location = _locations.TryGetValue(projectId, out var known)
            ? known
            : _locations[projectId] = await boardClient.ResolveProjectAsync(projectId, cancellationToken);

        return new CardBoard(projectId, location.Owner, location.Number);
    }
}
