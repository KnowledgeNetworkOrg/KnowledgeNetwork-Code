using KnowledgeNetworkCode.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.GitHub;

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

        gh.Args.ShouldBe(
            ["api", "--method", "DELETE", "repos/someone/some-repo/git/refs/heads/run/31-the-agent-steps-aaaaaaaa"]);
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

        (await Should.ThrowAsync<GitHubCliException>(
                () => client.DeleteAsync("someone/some-repo", "run/31-the-agent-steps-aaaaaaaa")))
            .ShouldBeOfType<GitHubCliException>();
    }
}
