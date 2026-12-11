using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Settings;

namespace KnowledgeNetworkCode.Orchestration.GitHub;

/// <summary>
/// Reads one board the way the page and the AI command both need it: the first listed board when
/// none is named, and always with what the settings say about it.
/// </summary>
public sealed class BoardReader(IGitHubBoardClient client, ListedBoards boards)
{
    public async Task<ProjectBoard> ReadAsync(ProjectLocation? location, CancellationToken cancellationToken)
    {
        if (location is null)
        {
            var first = boards.First.Board;
            location = new ProjectLocation(first.Owner, first.ProjectNumber);
        }

        var drawn = await client.GetBoardAsync(location.Owner, location.Number, cancellationToken);

        // Only a listed board's cards offer a run: the column mapping a run moves its card by
        // belongs to a listed board. A board whose project's picked branch is missing is not
        // configured either, and carries the sentence why, even when it is also the shipped
        // board that stands in while no project gives one.
        var refusal = boards.RefusalFor(location.Owner, location.Number);

        return drawn with
        {
            Owner = location.Owner,
            Number = location.Number,
            Configured = refusal is null && boards.Find(location.Owner, location.Number) is not null,
            SettingsRefusal = refusal,
        };
    }
}
