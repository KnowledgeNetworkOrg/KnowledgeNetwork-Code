using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.TestSupport.Rules;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.BranchRecord;

/// <summary>The commit checks, run against the store that keeps them in memory.</summary>
public sealed class InMemoryStepCommitsTests : StepCommitsContract
{
    protected override Task<(string Folder, IStepCommits Commits, IDisposable Repository)> NewRepositoryAsync()
    {
        var folder = new TempFolder("kn-in-memory-");
        var commits = new InMemoryStepCommits();

        commits.Start(folder.Path);

        return Task.FromResult((Folder: folder.Path, Commits: (IStepCommits)commits, Repository: (IDisposable)folder));
    }
}
