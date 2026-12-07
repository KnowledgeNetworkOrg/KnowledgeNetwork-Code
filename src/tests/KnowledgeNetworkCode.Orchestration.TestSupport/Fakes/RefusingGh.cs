using KnowledgeNetworkCode.Orchestration.GitHub;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>A GitHub CLI that always fails, with the sentence GitHub would have given.</summary>
internal sealed class RefusingGh(string stderr) : IGhCliRunner
{
    public Task<string> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken = default) =>
        throw new GitHubCliException($"The GitHub CLI exited with code 1: {stderr}");
}
