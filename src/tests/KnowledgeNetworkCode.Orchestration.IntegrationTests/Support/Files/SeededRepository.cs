using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Files;

/// <summary>
/// A throwaway working copy whose step commits are kept in memory, so no git program starts.
/// </summary>
/// <remarks>
/// The store is started on the folder the way a repository's first commit leaves it.
/// </remarks>
internal sealed class SeededRepository : ITestRepository, IDisposable
{
    private readonly TempFolder _folder;

    public SeededRepository()
    {
        _folder = new TempFolder("kn-seeded-");
        Commits = new InMemoryStepCommits();
        Commits.Start(_folder.Path);
    }

    public string Path => _folder.Path;

    /// <summary>The store itself, so a test can put an earlier step's words in directly.</summary>
    public InMemoryStepCommits Commits { get; }

    IStepCommits ITestRepository.Commits => Commits;

    public void Dispose() => _folder.Dispose();
}
