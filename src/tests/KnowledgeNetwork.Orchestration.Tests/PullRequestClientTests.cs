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
    public async Task OpenAsync_DraftAsked_SendsDraft()
    {
        var gh = new PretendGh("https://github.com/someone/some-repo/pull/50");

        await Open(gh, draft: true);

        // A draft asks for review later: the run opens it while it is still working, and landing
        // marks it ready when the work is done (#144).
        Assert.Contains("--draft", gh.Args);
    }

    [Fact]
    public async Task OpenAsync_DraftNotAsked_SendsNoDraft()
    {
        // A run with no review or approve step asks for its pull request at landing, ready from
        // the start: the flag is only sent when a draft was asked for.
        var gh = new PretendGh("https://github.com/someone/some-repo/pull/50");

        await Open(gh);

        Assert.DoesNotContain("--draft", gh.Args);
    }

    [Fact]
    public async Task OpenAsync_ReplyIsNotAddress_Throws()
    {
        var gh = new PretendGh("Warning: something happened\n");

        var thrown = await Assert.ThrowsAsync<GitHubCliException>(() => Open(gh));

        // Better to fail loudly than to hand back a pull request number nobody can open.
        Assert.Contains("did not say where the pull request is", thrown.Message);
    }

    [Fact]
    public async Task FindOpenAsync_AnOpenPullRequest_ReturnsIt()
    {
        // Find or open: a stop between creating the pull request and writing its number down must
        // not leave the retry opening a second one (#194).
        var gh = new PretendGh(
            "[{\"number\":50,\"url\":\"https://github.com/someone/some-repo/pull/50\"}]");

        var found = await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .FindOpenAsync("someone/some-repo", "run/35-land-0badcafe");

        Assert.NotNull(found);
        Assert.Equal(50, found!.Number);
        Assert.Equal("https://github.com/someone/some-repo/pull/50", found.Url);

        // The branch is named, so the search cannot pick up another run's pull request.
        Assert.Equal(
            ["pr", "list", "--repo", "someone/some-repo", "--head", "run/35-land-0badcafe", "--state", "open", "--json", "number,url"],
            gh.Args);
    }

    [Fact]
    public async Task FindOpenAsync_NoneOpen_ReturnsNull()
    {
        var gh = new PretendGh("[]");

        Assert.Null(await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .FindOpenAsync("someone/some-repo", "run/35-land-0badcafe"));
    }

    [Fact]
    public async Task FindOpenAsync_ReplyNotJson_Throws()
    {
        // A reply that cannot be read must fail loudly rather than be taken as "none", which would
        // open a second pull request.
        var gh = new PretendGh("not json");

        await Assert.ThrowsAsync<GitHubCliException>(() => new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .FindOpenAsync("someone/some-repo", "run/35-land-0badcafe"));
    }

    private static Task<PullRequest> Open(IGhCliRunner gh, bool draft = false) =>
        new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance).OpenAsync(
            new NewPullRequest
            {
                Repository = "someone/some-repo",
                Head = "run/35-land-0badcafe",
                Base = "main",
                Title = "Land a finished run as a pull request",
                Body = "Closes #35\n",
                Draft = draft,
            });

    [Fact]
    public async Task UpdateBodyAsync_Always_NamesRepositoryNumberAndSendsBodyAsFile()
    {
        var gh = new PretendGh("");

        await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .UpdateBodyAsync("someone/some-repo", 50, "Closes #35\n");

        // The repository and the pull request are both said out loud, and the body travels in a
        // file rather than as an argument, for the reason opening's body does.
        Assert.Equal(["pr", "edit", "50", "--repo", "someone/some-repo"], gh.Args.Take(5));
        Assert.Contains("--body-file", gh.Args);
        Assert.Contains("Closes #35", gh.Body);
        Assert.DoesNotContain(gh.Args, argument => argument.Contains("Closes #35"));
    }

    [Fact]
    public async Task MarkReadyAsync_Always_NamesRepositoryAndNumber()
    {
        var gh = new PretendGh("");

        await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .MarkReadyAsync("someone/some-repo", 50);

        // Nothing is inferred: the repository and the pull request are stated, exactly as they are
        // for a merge.
        Assert.Equal(["pr", "ready", "50", "--repo", "someone/some-repo"], gh.Args);
    }

    [Fact]
    public async Task MarkReadyAsync_PullRequestAlreadyReady_Succeeds()
    {
        // gh warns on stderr and exits zero for a pull request that is already ready, so a resumed
        // Land marking its own ready pull request again is done, not failed.
        var gh = new PretendGh("");

        await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .MarkReadyAsync("someone/some-repo", 50);

        Assert.Equal(["pr", "ready", "50", "--repo", "someone/some-repo"], gh.Args);
    }

    [Fact]
    public async Task MarkReadyAsync_GhRefuses_Throws()
    {
        // Only "already ready" is taken as done, and gh says that with exit zero. Any refusal, such
        // as a closed pull request, still fails Land rather than being read as marked.
        var gh = new RefusingGh("Pull request someone/some-repo#50 is closed. Only draft pull requests can be marked as \"ready for review\"");

        await Assert.ThrowsAsync<GitHubCliException>(() => new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .MarkReadyAsync("someone/some-repo", 50));
    }

    [Fact]
    public async Task CloseAsync_Always_NamesRepositoryAndNumber()
    {
        var gh = new PretendGh("");

        await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .CloseAsync("someone/some-repo", 50);

        Assert.Equal(["pr", "close", "50", "--repo", "someone/some-repo"], gh.Args);
    }

    [Fact]
    public async Task ReopenAsync_Always_NamesRepositoryAndNumber()
    {
        var gh = new PretendGh("");

        await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .ReopenAsync("someone/some-repo", 50);

        // A retried run's draft is reopened on the same repository and pull request, stated out
        // loud so no working copy on this machine is consulted.
        Assert.Equal(["pr", "reopen", "50", "--repo", "someone/some-repo"], gh.Args);
    }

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

    [Theory]
    [InlineData("{\"state\":\"OPEN\"}", PullRequestState.Open)]
    [InlineData("{\"state\":\"CLOSED\"}", PullRequestState.Closed)]
    [InlineData("{\"state\":\"MERGED\"}\n", PullRequestState.Merged)]
    public async Task StateAsync_Always_NamesRepositoryAndNumberAndReadsTheState(string output, PullRequestState expected)
    {
        // Discard closes and deletes on this answer alone, so it is read from the named pull request.
        var gh = new PretendGh(output);

        var state = await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .StateAsync("someone/some-repo", 50);

        Assert.Equal(expected, state);
        Assert.Equal(["pr", "view", "50", "--repo", "someone/some-repo", "--json", "state"], gh.Args);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"state\":\"DRAFT\"}")]
    [InlineData("{}")]
    public async Task StateAsync_ReplyNotAKnownState_Throws(string output)
    {
        // A state misread as open would close a merged pull request, so anything else is refused.
        var client = new PullRequestClient(new PretendGh(output), NullLogger<PullRequestClient>.Instance);

        await Assert.ThrowsAsync<GitHubCliException>(() => client.StateAsync("someone/some-repo", 50));
    }

    /// <summary>A GitHub CLI that exits the way <see cref="GhCliRunner"/> reports a refusal.</summary>
    private sealed class RefusingGh(string stderr) : IGhCliRunner
    {
        public Task<string> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken = default) =>
            throw new GitHubCliException($"The GitHub CLI exited with code 1: {stderr}");
    }
}
