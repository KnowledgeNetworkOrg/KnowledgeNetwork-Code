using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Settings;

namespace KnowledgeNetworkCode.Orchestration.Commands;

/// <summary>Which repositories an AI may read a card from.</summary>
/// <remarks>Stricter than the page: text an AI has read, such as a card, may tell it to read
/// somewhere else, so only the projects this tool is set up for are read (ADR-016 §3).</remarks>
public sealed class ReadableRepositories(ListedBoards boards, IRunCoordinator runs)
{
    public bool Includes(string repository)
    {
        var slash = repository.IndexOf('/');

        if (slash < 0)
        {
            return false;
        }

        var owner = repository[..slash].Trim();

        return boards.Owners.Any(listed =>
                string.Equals(listed, owner, StringComparison.OrdinalIgnoreCase))
            || runs.All().Any(run =>
                string.Equals(run.Repository, repository, StringComparison.OrdinalIgnoreCase));
    }
}
