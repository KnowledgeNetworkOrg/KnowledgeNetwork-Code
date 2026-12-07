using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.PullRequestText;

/// <summary>
/// Resolving and reading a card's run block out of its pull request, for a computer with no record.
/// </summary>
public sealed class PullRequestRunReaderTests
{
    [Fact]
    public async Task ReadAsync_MergedPullRequestClosingTheCard_ReadsItsRunBlock()
    {
        // gh issue view's own query carries no state and leaves merged pull requests out, so the
        // reader asks GraphQL for the merged one rather than trusting the first reference.
        var gh = new ScriptedGh(
            """
            {"data":{"repository":{"issueOrPullRequest":{"__typename":"Issue","closedByPullRequestsReferences":{"nodes":[
              {"number":12,"state":"OPEN"},{"number":231,"state":"MERGED"}]}}}}}
            """,
            Body);

        var reader = new PullRequestRunReader(gh, NullLogger<PullRequestRunReader>.Instance);

        var block = await reader.ReadAsync("someone/some-repo", 199);

        block.ShouldNotBeNull();
        block!.Card.ShouldBe(199);
        block.Steps.ShouldHaveSingleItem().Key.ShouldBe("step-plan-1");

        var query = QueryOf(gh.Calls[0]);

        query.ShouldContain("includeClosedPrs", Case.Sensitive);
        query.ShouldContain("state", Case.Sensitive);
        gh.Calls[1].ShouldContain("231");
    }

    [Fact]
    public async Task ReadAsync_CardIsItselfAPullRequest_ReadsItsOwnDescription()
    {
        // GitHub has no issue behind a pull request's number, and asking for one failed the read.
        var gh = new ScriptedGh(Itself("MERGED"), Body);

        var reader = new PullRequestRunReader(gh, NullLogger<PullRequestRunReader>.Instance);

        (await reader.ReadAsync("someone/some-repo", 199)).ShouldNotBeNull().PullRequest.ShouldBe(199);
        QueryOf(gh.Calls[0]).ShouldContain("issueOrPullRequest", Case.Sensitive);
    }

    [Fact]
    public async Task ReadAsync_NoPullRequestClosedTheIssue_ReadsNothing()
    {
        var gh = new ScriptedGh(
            """{"data":{"repository":{"issueOrPullRequest":{"__typename":"Issue","closedByPullRequestsReferences":{"nodes":[]}}}}}""");

        var reader = new PullRequestRunReader(gh, NullLogger<PullRequestRunReader>.Instance);

        (await reader.ReadAsync("someone/some-repo", 199)).ShouldBeNull();
        QueryOf(gh.Calls.ShouldHaveSingleItem()).ShouldContain("issueOrPullRequest", Case.Sensitive);
    }

    [Fact]
    public async Task ReadAsync_TwoMergedPullRequestsClosedTheIssue_ReadsTheLastListed()
    {
        var gh = new ScriptedGh(
            """
            {"data":{"repository":{"issueOrPullRequest":{"__typename":"Issue","closedByPullRequestsReferences":{"nodes":[
              {"number":231,"state":"MERGED"},{"number":240,"state":"MERGED"}]}}}}}
            """,
            Body);

        var reader = new PullRequestRunReader(gh, NullLogger<PullRequestRunReader>.Instance);

        (await reader.ReadAsync("someone/some-repo", 199)).ShouldNotBeNull().PullRequest.ShouldBe(240);
    }

    [Fact]
    public async Task ReadAsync_MergedPullRequestReadTwice_AsksGitHubOnce()
    {
        // A merged pull request's description no longer changes, so its block is kept.
        var gh = new ScriptedGh(Itself("MERGED"), Body);

        var reader = new PullRequestRunReader(gh, NullLogger<PullRequestRunReader>.Instance);

        await reader.ReadAsync("someone/some-repo", 199);

        (await reader.ReadAsync("someone/some-repo", 199)).ShouldNotBeNull();
        gh.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task ReadAsync_OpenPullRequestReadTwice_AsksGitHubBothTimes()
    {
        // An open pull request's description is rebuilt after every step, so a kept one would go stale.
        var gh = new ScriptedGh(Itself("OPEN"), Body, Itself("OPEN"), Body);

        var reader = new PullRequestRunReader(gh, NullLogger<PullRequestRunReader>.Instance);

        await reader.ReadAsync("someone/some-repo", 199);

        (await reader.ReadAsync("someone/some-repo", 199)).ShouldNotBeNull();
        gh.Calls.Count.ShouldBe(4);
    }

    /// <summary>A pull request's description as <c>gh pr view --json body</c> answers it, with a block of one step.</summary>
    private const string Body = """
        {"body":"Closes #199\n\n<!-- kn-code-run v1\n{\"v\":1,\"card\":199,\"steps\":[{\"key\":\"step-plan-1\",\"name\":\"plan\",\"kind\":\"Plan\",\"state\":\"done\",\"round\":1,\"sentence\":\"Planned.\"}]}\n-->"}
        """;

    private static string QueryOf(IReadOnlyList<string> call) =>
        call.Single(arg => arg.StartsWith("query=", StringComparison.Ordinal));

    /// <summary>GitHub's answer for card #199 when the card is itself a pull request.</summary>
    private static string Itself(string state) =>
        """{"data":{"repository":{"issueOrPullRequest":{"__typename":"PullRequest","number":199,"state":"STATE"}}}}"""
            .Replace("STATE", state, StringComparison.Ordinal);

    /// <summary>A GitHub CLI that answers each call with the next scripted answer.</summary>
    private sealed class ScriptedGh(params string[] answers) : IGhCliRunner
    {
        private int _at;

        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<string> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken = default)
        {
            Calls.Add(args);

            return Task.FromResult(answers[Math.Min(_at++, answers.Length - 1)]);
        }
    }
}
