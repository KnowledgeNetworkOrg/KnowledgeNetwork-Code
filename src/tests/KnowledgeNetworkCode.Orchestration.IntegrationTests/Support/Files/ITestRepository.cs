using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Files;

/// <summary>
/// A working copy a step runs in, and the store its commits go to: real git, or a store in memory.
/// </summary>
/// <remarks>
/// What a step sees of its repository. A test that asserts no git artifact names this rather than
/// a real repository, so the same step runs over <see cref="InMemoryStepCommits"/> and no git
/// program starts.
/// </remarks>
internal interface ITestRepository
{
    string Path { get; }

    IStepCommits Commits { get; }
}
