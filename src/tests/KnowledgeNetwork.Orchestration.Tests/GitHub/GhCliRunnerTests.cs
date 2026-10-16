using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests.GitHub;

public sealed class GhCliRunnerTests
{
    /// <summary>What gh 2.100 printed for <c>node(id:)</c> with an unknown item id, before exiting 1.</summary>
    private const string NotFoundAnswer = """
        {"data":{"node":null},"errors":[{"type":"NOT_FOUND","path":["node"],"locations":[{"line":1,"column":21}],"message":"Could not resolve to a node with the global id of 'PVTI_gone'"}]}
        """;

    /// <summary>
    /// What gh printed in October 2026 for <c>updateProjectV2ItemPosition</c> with an unknown id: the
    /// path names the mutation, whichever of its ids it was.
    /// </summary>
    private const string MutationNotFoundAnswer = """
        {"data":{"updateProjectV2ItemPosition":null},"errors":[{"type":"NOT_FOUND","path":["updateProjectV2ItemPosition"],"locations":[{"line":1,"column":51}],"message":"Could not resolve to a node with the global id of 'PVTI_prev'"}]}
        """;

    [Fact]
    public async Task RunAsync_GraphQlNotFound_ThrowsNotFound()
    {
        // gh exits 1 on a NOT_FOUND, so only the answer it printed tells a missing card from an outage.
        var runner = Runner(new ProcessResult(
            1, NotFoundAnswer, "gh: Could not resolve to a node with the global id of 'PVTI_gone'\n"));

        var caught = await Assert.ThrowsAsync<GitHubCliException>(() => runner.RunAsync(["api", "graphql"]));

        Assert.True(caught.NotFound);
        Assert.Contains("PVTI_gone", caught.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("""{"errors":[{"type":"FORBIDDEN","message":"Resource not accessible by integration"}]}""")]
    public async Task RunAsync_OtherFailure_NotFoundIsFalse(string output)
    {
        // Only GitHub saying the node is missing may become a 404; anything else is still upstream.
        var runner = Runner(new ProcessResult(1, output, "gh: something went wrong\n"));

        var caught = await Assert.ThrowsAsync<GitHubCliException>(() => runner.RunAsync(["api", "graphql"]));

        Assert.False(caught.NotFound);
        Assert.Empty(caught.NotFoundIds);
    }

    [Fact]
    public async Task RunAsync_GraphQlNotFound_NamesTheMissingId()
    {
        // A mutation naming two cards gets the same path for either, so only the id says which is gone.
        var runner = Runner(new ProcessResult(
            1, MutationNotFoundAnswer, "gh: Could not resolve to a node with the global id of 'PVTI_prev'\n"));

        var caught = await Assert.ThrowsAsync<GitHubCliException>(() => runner.RunAsync(["api", "graphql"]));

        Assert.Equal(["PVTI_prev"], caught.NotFoundIds);
    }

    private static GhCliRunner Runner(ProcessResult result) =>
        new(new PretendProcesses().Answers("gh", result), NullLogger<GhCliRunner>.Instance);
}
