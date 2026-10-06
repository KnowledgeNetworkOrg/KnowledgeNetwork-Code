using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Reading an issue's text for a person opening its card.
/// </summary>
/// <remarks>
/// Unlike a run's read, which carries on without the text, this one is said to the person, so a
/// failure travels as GitHub's own sentence instead of turning into "no such issue".
/// </remarks>
public sealed class GitHubIssueReaderTests
{
    [Fact]
    public async Task ReadBodyAsync_Always_AsksForTheBodyAlone()
    {
        // The popup shows the text and nothing else, and an issue's comments can be long: asking
        // for them too would cost every opening for words nobody reads.
        var gh = new PretendGh("""{"body":"## What\nThe popup."}""");

        var body = await Reader(gh).ReadBodyAsync("someone/some-repo", 262);

        Assert.Equal("## What\nThe popup.", body);
        Assert.Equal(
            ["issue", "view", "262", "--repo", "someone/some-repo", "--json", "body"],
            gh.Args);
    }

    [Fact]
    public async Task ReadBodyAsync_NullBody_ReturnsEmpty()
    {
        // An issue opened with no description has a null body, which is a card with no text, not
        // a failure to read one.
        var body = await Reader(new PretendGh("""{"body":null}""")).ReadBodyAsync("someone/some-repo", 262);

        Assert.Equal("", body);
    }

    [Fact]
    public async Task ReadBodyAsync_GhFails_Throws()
    {
        // Signed out or offline: the person needs gh's own sentence to know which, so the failure
        // is not swallowed into a null the way a run's read is.
        var reader = Reader(new FailingGh("gh: To get started with GitHub CLI, please run: gh auth login"));

        var thrown = await Assert.ThrowsAsync<GitHubCliException>(() => reader.ReadBodyAsync("someone/some-repo", 262));

        Assert.Contains("gh auth login", thrown.Message);
    }

    [Theory]
    [InlineData("""{"title":"no body here"}""")]
    [InlineData("""{"body":42}""")]
    [InlineData("not json")]
    public async Task ReadBodyAsync_UnreadableReply_Throws(string reply)
    {
        // A reply that is not an issue's text is said as a GitHub failure, never shown as the card's
        // text or thrown as something the endpoint does not catch.
        var reader = Reader(new PretendGh(reply));

        await Assert.ThrowsAsync<GitHubCliException>(() => reader.ReadBodyAsync("someone/some-repo", 262));
    }

    private static GitHubIssueReader Reader(IGhCliRunner gh) =>
        new(gh, NullLogger<GitHubIssueReader>.Instance);

    private sealed class FailingGh(string message) : IGhCliRunner
    {
        public Task<string> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken = default) =>
            throw new GitHubCliException(message);
    }
}
