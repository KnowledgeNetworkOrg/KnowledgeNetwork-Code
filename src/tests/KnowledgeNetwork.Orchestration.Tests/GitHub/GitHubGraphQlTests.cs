using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Tests.Support.Fakes;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.GitHub;

/// <summary>The one place a GraphQL argument list is built.</summary>
public sealed class GitHubGraphQlTests
{
    [Fact]
    public async Task GraphQlAsync_TextVariable_SendsLowerF()
    {
        var gh = new RecordingGh();

        await gh.GraphQlAsync("query { x }", [GraphQlVariable.Text("item", "PVTI_x")]);

        gh.Calls.ShouldHaveSingleItem().ShouldBe(["api", "graphql", "-f", "item=PVTI_x", "-f", "query=query { x }"]);
    }

    [Fact]
    public async Task GraphQlAsync_NumberVariable_SendsUpperF()
    {
        var gh = new RecordingGh();

        await gh.GraphQlAsync("query { x }", [GraphQlVariable.Number("number", 262)]);

        gh.Calls.ShouldHaveSingleItem().ShouldBe(["api", "graphql", "-F", "number=262", "-f", "query=query { x }"]);
    }

    [Fact]
    public async Task GraphQlAsync_SeveralVariables_KeepsTheirOrderAndSendsTheQueryLast()
    {
        var gh = new RecordingGh();

        await gh.GraphQlAsync(
            "the query",
            [
                GraphQlVariable.Text("login", "someone"),
                GraphQlVariable.Number("number", 262),
                GraphQlVariable.Text("after", "cursor"),
            ]);

        gh.Calls.ShouldHaveSingleItem().ShouldBe(
        [
            "api", "graphql",
            "-f", "login=someone",
            "-F", "number=262",
            "-f", "after=cursor",
            "-f", "query=the query",
        ]);
    }

    [Fact]
    public async Task GraphQlAsync_GhAnswers_ReturnsItsTextUnchanged()
    {
        var gh = new RecordingGh();

        var answer = await gh.GraphQlAsync("query { x }", []);

        answer.ShouldBe("""{"data":{"updateProjectV2ItemFieldValue":{"projectV2Item":{"id":"PVTI_x"}}}}""");
    }
}
