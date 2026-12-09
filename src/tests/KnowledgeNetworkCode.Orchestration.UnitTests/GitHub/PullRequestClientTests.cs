using System.Globalization;
using System.Text.RegularExpressions;
using KnowledgeNetworkCode.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.GitHub;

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

        opened.Number.ShouldBe(50);
        opened.Url.ShouldBe("https://github.com/someone/some-repo/pull/50");

        // The repository, the branch and the branch it merges into are all said out loud, so the
        // local working copy is never consulted to work out where this is being sent.
        gh.Args.ShouldContain("--repo");
        gh.Args.ShouldContain("someone/some-repo");
        gh.Args.ShouldContain("--head");
        gh.Args.ShouldContain("run/35-land-0badcafe");
        gh.Args.ShouldContain("--base");
        gh.Args.ShouldContain("main");
    }

    [Fact]
    public async Task OpenAsync_Always_SendsBodyAsFile()
    {
        var gh = new PretendGh("https://github.com/someone/some-repo/pull/50");

        await Open(gh);

        // A pull request body is long, full of newlines and markdown, and partly written by an
        // agent. All three are reasons it must not travel as a command-line argument.
        gh.Body.ShouldContain("Closes #35", Case.Sensitive);
        gh.Args.ShouldNotContain(argument => argument.Contains("Closes #35"));
    }

    [Fact]
    public async Task OpenAsync_DraftAsked_SendsDraft()
    {
        var gh = new PretendGh("https://github.com/someone/some-repo/pull/50");

        await Open(gh, draft: true);

        // A draft asks for review later: the run opens it while it is still working, and landing
        // marks it ready when the work is done (#144).
        gh.Args.ShouldContain("--draft");
    }

    [Fact]
    public async Task OpenAsync_DraftNotAsked_SendsNoDraft()
    {
        // A run with no review or approve step asks for its pull request at landing, ready from
        // the start: the flag is only sent when a draft was asked for.
        var gh = new PretendGh("https://github.com/someone/some-repo/pull/50");

        await Open(gh);

        gh.Args.ShouldNotContain("--draft");
    }

    [Fact]
    public async Task OpenAsync_ReplyIsNotAddress_Throws()
    {
        var gh = new PretendGh("Warning: something happened\n");

        var thrown = await Should.ThrowAsync<GitHubCliException>(() => Open(gh));
        thrown.ShouldBeOfType<GitHubCliException>();

        // Better to fail loudly than to hand back a pull request number nobody can open.
        thrown.Message.ShouldContain("did not say where the pull request is", Case.Sensitive);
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

        found.ShouldNotBeNull();
        found!.Number.ShouldBe(50);
        found.Url.ShouldBe("https://github.com/someone/some-repo/pull/50");

        // The branch is named, so the search cannot pick up another run's pull request.
        gh.Args.ShouldBe(
            ["pr", "list", "--repo", "someone/some-repo", "--head", "run/35-land-0badcafe", "--state", "open", "--json", "number,url"]);
    }

    [Fact]
    public async Task FindOpenAsync_NoneOpen_ReturnsNull()
    {
        var gh = new PretendGh("[]");

        (await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .FindOpenAsync("someone/some-repo", "run/35-land-0badcafe")).ShouldBeNull();
    }

    [Fact]
    public async Task FindOpenAsync_ReplyNotJson_Throws()
    {
        // A reply that cannot be read must fail loudly rather than be taken as "none", which would
        // open a second pull request.
        var gh = new PretendGh("not json");

        (await Should.ThrowAsync<GitHubCliException>(() => new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
                .FindOpenAsync("someone/some-repo", "run/35-land-0badcafe")))
            .ShouldBeOfType<GitHubCliException>();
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
        gh.Args.Take(5).ShouldBe(["pr", "edit", "50", "--repo", "someone/some-repo"]);
        gh.Args.ShouldContain("--body-file");
        gh.Body.ShouldContain("Closes #35", Case.Sensitive);
        gh.Args.ShouldNotContain(argument => argument.Contains("Closes #35"));
    }

    [Fact]
    public async Task PostCommentAsync_Always_PostsToTheIssuesCommentsEndpointWithTheBodyInAFile()
    {
        var gh = new PretendGh("""{"html_url":"https://github.com/someone/some-repo/pull/50#issuecomment-1"}""");

        var url = await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .PostCommentAsync("someone/some-repo", 50, "The reviews found nothing.");

        url.ShouldBe("https://github.com/someone/some-repo/pull/50#issuecomment-1");
        gh.Args.Take(4).ShouldBe(["api", "--method", "POST", "repos/someone/some-repo/issues/50/comments"]);
        gh.Args.ShouldContain("--input");
        gh.Body.ShouldContain("The reviews found nothing.", Case.Sensitive);
        gh.Args.ShouldNotContain(argument => argument.Contains("The reviews found nothing.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PostCommentAsync_GhRefuses_Throws()
    {
        var gh = new RefusingGh("HTTP 403: Resource not accessible by integration");

        (await Should.ThrowAsync<GitHubCliException>(() => new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
                .PostCommentAsync("someone/some-repo", 50, "The reviews.")))
            .ShouldBeOfType<GitHubCliException>();
    }

    [Fact]
    public async Task PostCommentAsync_ReplyHasNoAddress_Throws()
    {
        var gh = new PretendGh("{}");

        (await Should.ThrowAsync<GitHubCliException>(() => new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
                .PostCommentAsync("someone/some-repo", 50, "The reviews.")))
            .ShouldBeOfType<GitHubCliException>();
    }

    [Fact]
    public async Task MarkReadyAsync_Always_NamesRepositoryAndNumber()
    {
        var gh = new PretendGh("");

        await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .MarkReadyAsync("someone/some-repo", 50);

        // Nothing is inferred: the repository and the pull request are stated, exactly as they are
        // for a merge.
        gh.Args.ShouldBe(["pr", "ready", "50", "--repo", "someone/some-repo"]);
    }

    [Fact]
    public async Task MarkReadyAsync_PullRequestAlreadyReady_Succeeds()
    {
        // gh warns on stderr and exits zero for a pull request that is already ready, so a resumed
        // Land marking its own ready pull request again is done, not failed.
        var gh = new PretendGh("");

        await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .MarkReadyAsync("someone/some-repo", 50);

        gh.Args.ShouldBe(["pr", "ready", "50", "--repo", "someone/some-repo"]);
    }

    [Fact]
    public async Task MarkReadyAsync_GhRefuses_Throws()
    {
        // Only "already ready" is taken as done, and gh says that with exit zero. Any refusal, such
        // as a closed pull request, still fails Land rather than being read as marked.
        var gh = new RefusingGh("Pull request someone/some-repo#50 is closed. Only draft pull requests can be marked as \"ready for review\"");

        (await Should.ThrowAsync<GitHubCliException>(() => new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
                .MarkReadyAsync("someone/some-repo", 50)))
            .ShouldBeOfType<GitHubCliException>();
    }

    [Fact]
    public async Task CloseAsync_Always_NamesRepositoryAndNumber()
    {
        var gh = new PretendGh("");

        await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .CloseAsync("someone/some-repo", 50);

        gh.Args.ShouldBe(["pr", "close", "50", "--repo", "someone/some-repo"]);
    }

    [Fact]
    public async Task ReopenAsync_Always_NamesRepositoryAndNumber()
    {
        var gh = new PretendGh("");

        await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .ReopenAsync("someone/some-repo", 50);

        // A retried run's draft is reopened on the same repository and pull request, stated out
        // loud so no working copy on this machine is consulted.
        gh.Args.ShouldBe(["pr", "reopen", "50", "--repo", "someone/some-repo"]);
    }

    [Fact]
    public async Task MergeAsync_Always_NamesRepositoryAndNumber()
    {
        var gh = new PretendGh("");
        var client = new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance);

        await client.MergeAsync("someone/some-repo", 50);

        // The repository and the pull request are both said out loud, so no working copy on this
        // machine is consulted to work out what is being merged.
        gh.Args.ShouldBe(["pr", "merge", "50", "--repo", "someone/some-repo", "--squash"]);
    }

    [Fact]
    public async Task MergeAsync_Always_Squashes()
    {
        // The repository allows only squash merges, and the strategy is asked for by name rather
        // than left to a default somebody can change without this code noticing.
        var gh = new PretendGh("");

        await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .MergeAsync("someone/some-repo", 50);

        gh.Args.ShouldContain("--squash");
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

        state.ShouldBe(expected);
        gh.Args.ShouldBe(["pr", "view", "50", "--repo", "someone/some-repo", "--json", "state"]);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"state\":\"DRAFT\"}")]
    [InlineData("{}")]
    public async Task StateAsync_ReplyNotAKnownState_Throws(string output)
    {
        // A state misread as open would close a merged pull request, so anything else is refused.
        var client = new PullRequestClient(new PretendGh(output), NullLogger<PullRequestClient>.Instance);

        (await Should.ThrowAsync<GitHubCliException>(() => client.StateAsync("someone/some-repo", 50)))
            .ShouldBeOfType<GitHubCliException>();
    }

    [Fact]
    public async Task StatesAsync_Always_AsksOneRequestAndReadsEachState()
    {
        var gh = new PretendGh(
            """{"data":{"repository":{"pr50":{"state":"OPEN"},"pr51":{"state":"MERGED"},"pr52":null}}}""");

        var states = await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .StatesAsync("someone/some-repo", [50, 51, 52]);

        // A missing alias is left out rather than guessed at.
        states.Keys.ShouldBe([50, 51]);
        states[50].ShouldBe(PullRequestState.Open);
        states[51].ShouldBe(PullRequestState.Merged);

        gh.Args.Take(2).ShouldBe(["api", "graphql"]);

        var args = gh.Args.ToList();
        var ownerAt = args.IndexOf("owner=someone");
        ownerAt.ShouldBeGreaterThan(0);
        args[ownerAt - 1].ShouldBe("-f");

        var nameAt = args.IndexOf("name=some-repo");
        nameAt.ShouldBeGreaterThan(0);
        args[nameAt - 1].ShouldBe("-f");

        var query = gh.Args.Single(argument => argument.StartsWith("query=", StringComparison.Ordinal));

        query.ShouldContain("pr50: pullRequest(number: 50)");
        query.ShouldContain("pr51: pullRequest(number: 51)");
        query.ShouldContain("pr52: pullRequest(number: 52)");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"data\":{\"repository\":{\"pr50\":{\"state\":\"DRAFT\"}}}}")]
    [InlineData("{}")]
    [InlineData("{\"data\":{\"repository\":null}}")]
    public async Task StatesAsync_ReplyNotAKnownState_Throws(string output)
    {
        // A state misread as open would close a merged pull request, so anything else is refused.
        var client = new PullRequestClient(new PretendGh(output), NullLogger<PullRequestClient>.Instance);

        (await Should.ThrowAsync<GitHubCliException>(() => client.StatesAsync("someone/some-repo", [50])))
            .ShouldBeOfType<GitHubCliException>();
    }

    [Fact]
    public async Task StatesAsync_MoreNumbersThanTheCap_AsksInChunksOfFifty()
    {
        var gh = new AnsweringGh(args =>
        {
            var states = string.Join(
                ",",
                Aliases(args).Select(number => $"\"pr{number}\":{{\"state\":\"OPEN\"}}"));

            return Task.FromResult("{\"data\":{\"repository\":{" + states + "}}}");
        });

        var states = await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .StatesAsync("someone/some-repo", [.. Enumerable.Range(1, 120)]);

        gh.Calls.Select(call => Aliases(call).Count).ShouldBe([50, 50, 20]);
        states.Count.ShouldBe(120);
    }

    [Fact]
    public async Task StatesAsync_ChunkHoldsAMissingPullRequest_ReadsEachOneAlone()
    {
        var gh = new AnsweringGh(args =>
        {
            if (args.Contains("graphql"))
            {
                throw new GitHubCliException(
                    "The GitHub CLI exited with code 1: gh: Could not resolve to a PullRequest with the number of 51. (repository.pullRequest)",
                    notFound: true);
            }

            var number = int.Parse(args[2], CultureInfo.InvariantCulture);

            if (number == 51)
            {
                throw new GitHubCliException(
                    "GraphQL: Could not resolve to a PullRequest with the number of 51. (repository.pullRequest)");
            }

            return Task.FromResult("{\"state\":\"OPEN\"}");
        });

        var states = await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .StatesAsync("someone/some-repo", [50, 51]);

        states.Keys.ShouldBe([50]);
        states[50].ShouldBe(PullRequestState.Open);
        gh.Calls.Count.ShouldBe(3);
    }

    [Fact]
    public async Task StatesAsync_RepositoryMissing_AsksNothingMore()
    {
        var gh = new AnsweringGh(_ => throw new GitHubCliException(
            "The GitHub CLI exited with code 1: GraphQL: Could not resolve to a Repository with the name 'someone/gone'. (repository)",
            notFound: true));

        var states = await new PullRequestClient(gh, NullLogger<PullRequestClient>.Instance)
            .StatesAsync("someone/gone", [50]);

        states.ShouldBeEmpty();
        gh.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task StatesAsync_OtherRefusal_Throws()
    {
        // "Could not resolve host" is a network failure, not a gone pull request, so the run is kept.
        var gh = new AnsweringGh(_ => throw new GitHubCliException(
            "The GitHub CLI exited with code 1: Could not resolve host: github.com"));

        (await Should.ThrowAsync<GitHubCliException>(() => new PullRequestClient(
                gh, NullLogger<PullRequestClient>.Instance)
            .StatesAsync("someone/some-repo", [50])))
            .ShouldBeOfType<GitHubCliException>();
    }

    private static readonly Regex AliasNumbers = new(@"pr(\d+): pullRequest\(number: \d+\)");

    private static IReadOnlyList<int> Aliases(IReadOnlyList<string> args)
    {
        var query = args.Single(argument => argument.StartsWith("query=", StringComparison.Ordinal));

        return
        [
            .. AliasNumbers.Matches(query)
                .Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)),
        ];
    }

    /// <summary>A GitHub CLI that answers by a function of the arguments, and records each call.</summary>
    private sealed class AnsweringGh(Func<IReadOnlyList<string>, Task<string>> answer) : IGhCliRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public async Task<string> RunAsync(
            IReadOnlyList<string> args,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(args);

            return await answer(args);
        }
    }
}
