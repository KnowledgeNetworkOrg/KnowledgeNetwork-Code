using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.GitHub;

namespace KnowledgeNetwork.Orchestration.Tests.Support.Fakes;

/// <summary>A board that answers with whatever the test set, and counts how often it was asked.</summary>
internal sealed class PretendBoards(ProjectBoard board) : IGitHubBoardClient
{
    public ProjectBoard Board { get; set; } = board;

    public int Reads { get; private set; }

    public Task<ProjectBoard> GetBoardAsync(
        string owner,
        int projectNumber,
        CancellationToken cancellationToken = default)
    {
        Reads++;

        return Task.FromResult(Board);
    }
}
