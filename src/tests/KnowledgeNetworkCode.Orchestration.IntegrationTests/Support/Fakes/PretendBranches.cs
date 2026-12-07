using KnowledgeNetworkCode.Orchestration.GitHub;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>A GitHub that records the branches it was asked to delete, and never leaves the machine.</summary>
internal sealed class PretendBranches(string? refuse = null) : IBranchClient
{
    /// <summary>The branches it was asked to delete, in order, as repository and branch.</summary>
    public List<(string Repository, string Branch)> Deleted { get; } = [];

    public Task DeleteAsync(
        string repository,
        string branch,
        CancellationToken cancellationToken = default)
    {
        Deleted.Add((repository, branch));

        if (refuse is { } why)
        {
            throw new GitHubCliException(why);
        }

        return Task.CompletedTask;
    }
}
