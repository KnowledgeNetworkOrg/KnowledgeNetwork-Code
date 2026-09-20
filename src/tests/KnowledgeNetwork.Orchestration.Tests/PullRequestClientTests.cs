using KnowledgeNetwork.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Opening a pull request, which is the only thing in this tool that writes to GitHub.
/// </summary>
/// <remarks>
/// What is worth checking here is small and specific: that nothing about where this goes is left
/// to be inferred from the machine it runs on, that the body travels in a file rather than as an
/// argument, and that a reply which is not an address is called out instead of being half-parsed
/// into a wrong pull request number.
/// </remarks>
public sealed class PullRequestClientTests
{
    [Fact]
    public async Task OpenAsync_Always_NamesRepositoryHeadAndBase()
    {
        var gh = new PretendGh("https://github.com/someone/some-repo/pull/50\n");
        var opened = await Open(gh);

        Assert.Equal(50, opened.Number);
        Assert.Equal("https://github.com/someone/some-repo/pull/50", opened.Url);

        // The repository, the branch and the branch it merges into are all said out loud, so the
        // local working copy is never consulted to work out where this is being sent.
        Assert.Contains("--repo", gh.Args);
        Assert.Contains("someone/some-repo", gh.Args);
        Assert.Contains("--head", gh.Args);
        Assert.Contains("run/35-land-0badcafe", gh.Args);
        Assert.Contains("--base", gh.Args);
        Assert.Contains("main", gh.Args);
    }

    [Fact]
    public async Task OpenAsync_Always_SendsBodyAsFile()
    {
        var gh = new PretendGh("https://github.com/someone/some-repo/pull/50");

        await Open(gh);

        // A pull request body is long, full of newlines and markdown, and partly written by an
        // agent. All three are reasons it must not travel as a command-line argument.
        Assert.Contains("Closes #35", gh.Body);
        Assert.DoesNotContain(gh.Args, argument => argument.Contains("Closes #35"));
    }

    [Fact]
    public async Task OpenAsync_ReplyIsNotAddress_Throws()
    {
        var gh = new PretendGh("Warning: something happened\n");

        var thrown = await Assert.ThrowsAsync<GitHubCliException>(() => Open(gh));

        // Better to fail loudly than to hand back a pull request number nobody can open.
        Assert.Contains("did not say where the pull request is", thrown.Message);
    }

    private static Task<PullRequest> Open(IGhCliRunner gh) =>
        new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance).OpenAsync(
            new NewPullRequest
            {
                Repository = "someone/some-repo",
                Head = "run/35-land-0badcafe",
                Base = "main",
                Title = "Land a finished run as a pull request",
                Body = "Closes #35\n",
            });

    [Fact]
    public async Task MergeAsync_Always_NamesRepositoryAndNumber()
    {
        var gh = new PretendGh("");
        var client = new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance);

        await client.MergeAsync("someone/some-repo", 50);

        // The repository and the pull request are both said out loud, so no working copy on this
        // machine is consulted to work out what is being merged.
        Assert.Equal(["pr", "merge", "50", "--repo", "someone/some-repo", "--squash"], gh.Args);
    }

    [Fact]
    public async Task MergeAsync_Always_Squashes()
    {
        // The repository allows only squash merges, and the strategy is asked for by name rather
        // than left to a default somebody can change without this code noticing.
        var gh = new PretendGh("");

        await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .MergeAsync("someone/some-repo", 50);

        Assert.Contains("--squash", gh.Args);
    }
}
