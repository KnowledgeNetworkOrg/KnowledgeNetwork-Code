using KnowledgeNetwork.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// A stand-in for the GitHub CLI that answers with whatever the test says, and reads the body file
/// it was pointed at before it disappears.
/// </summary>
internal sealed class PretendGh(string output) : IGhCliRunner
{
    public IReadOnlyList<string> Args { get; private set; } = [];

    /// <summary>What was actually in the file the CLI was told to read the body from.</summary>
    public string Body { get; private set; } = "";

    public async Task<string> RunAsync(
        IReadOnlyList<string> args,
        CancellationToken cancellationToken = default)
    {
        Args = args;

        var at = args.ToList().IndexOf("--body-file");

        if (at >= 0 && at + 1 < args.Count)
        {
            Body = await File.ReadAllTextAsync(args[at + 1], cancellationToken);
        }

        return output;
    }
}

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
    public async Task States_where_the_pull_request_goes_rather_than_letting_it_be_inferred()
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
    public async Task Sends_the_body_as_a_file_rather_than_as_an_argument()
    {
        var gh = new PretendGh("https://github.com/someone/some-repo/pull/50");

        await Open(gh);

        // A pull request body is long, full of newlines and markdown, and partly written by an
        // agent. All three are reasons it must not travel as a command-line argument.
        Assert.Contains("Closes #35", gh.Body);
        Assert.DoesNotContain(gh.Args, argument => argument.Contains("Closes #35"));
    }

    [Fact]
    public async Task Complains_when_the_CLI_says_something_that_is_not_an_address()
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
}
