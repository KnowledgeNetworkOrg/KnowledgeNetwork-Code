using KnowledgeNetwork.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>Deleting a run's branch on GitHub, the one destructive call Discard makes.</summary>
public sealed class BranchClientTests
{
    [Fact]
    public async Task DeleteAsync_Always_NamesTheBranchRef()
    {
        // Through the API rather than git, because Discard deletes the working copy it would need.
        var gh = new PretendGh("");

        await new BranchClient(gh, NullLogger<BranchClient>.Instance)
            .DeleteAsync("someone/some-repo", "run/31-the-agent-steps-aaaaaaaa");

        Assert.Equal(
            ["api", "--method", "DELETE", "repos/someone/some-repo/git/refs/heads/run/31-the-agent-steps-aaaaaaaa"],
            gh.Args);
    }

    [Theory]
    [InlineData("gh: Not Found (HTTP 404)")]
    [InlineData("gh: Reference does not exist (HTTP 422)")]
    public async Task DeleteAsync_BranchAlreadyGone_IsNotAnError(string stderr)
    {
        // A branch gone already is what the call was for, such as one GitHub deleted on a merge.
        var client = new BranchClient(new RefusingGh(stderr), NullLogger<BranchClient>.Instance);

        await client.DeleteAsync("someone/some-repo", "run/31-the-agent-steps-aaaaaaaa");
    }

    [Fact]
    public async Task DeleteAsync_RulesetRefuses_Throws()
    {
        // The branch is still there, so this is a refusal the person should hear about in the log.
        var client = new BranchClient(
            new RefusingGh("gh: Repository rule violations found (HTTP 422)"), NullLogger<BranchClient>.Instance);

        await Assert.ThrowsAsync<GitHubCliException>(
            () => client.DeleteAsync("someone/some-repo", "run/31-the-agent-steps-aaaaaaaa"));
    }

    /// <summary>A GitHub CLI that exits the way <see cref="GhCliRunner"/> reports a refusal.</summary>
    private sealed class RefusingGh(string stderr) : IGhCliRunner
    {
        public Task<string> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken = default) =>
            throw new GitHubCliException($"The GitHub CLI exited with code 1: {stderr}");
    }
}
