using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Agents;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

/// <summary>How Claude Code's answer becomes the board's model list.</summary>
public sealed class ClaudeModelListingTests
{
    [Fact]
    public void Read_GoodAnswer_GivesEachModelAndItsDetails()
    {
        const string answer = """
            {"type":"control_response","response":{"subtype":"success","request_id":"kncode-models","response":{"models":[
              {"value":"opus","displayName":"Opus 5.5","description":"Most capable","resolvedModel":"claude-opus-5-5"},
              {"value":"fable","displayName":"Fable 5.1","description":"Fast and capable","resolvedModel":"claude-fable-5-1"},
              {"value":"claude-opus-4-6","displayName":"Opus 4.6","description":"Earlier Opus","resolvedModel":"claude-opus-4-6"}
            ]}}}
            """;

        var details = ClaudeModelListing.Read(JsonNode.Parse(answer))!;

        details.Select(model => model.Value).ShouldBe(["opus", "fable", "claude-opus-4-6"]);
        details[0].DisplayName.ShouldBe("Opus 5.5");
        details[0].Description.ShouldBe("Most capable");
        details[0].ResolvedModel.ShouldBe("claude-opus-5-5");
        details[2].DisplayName.ShouldBe("Opus 4.6");
    }

    [Fact]
    public void Read_ModelWithOnlyAValue_TrimsItAndLeavesTheDetailsEmpty()
    {
        const string answer = """
            {"type":"control_response","response":{"subtype":"success","request_id":"kncode-models","response":{"models":[
              {"value":"  opus  "}
            ]}}}
            """;

        var details = ClaudeModelListing.Read(JsonNode.Parse(answer))!;

        var model = details.ShouldHaveSingleItem();
        model.Value.ShouldBe("opus");
        model.DisplayName.ShouldBeEmpty();
        model.Description.ShouldBeEmpty();
        model.ResolvedModel.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(
        """
        {"type":"control_response","response":{"subtype":"success","request_id":"kncode-models","response":{"models":[
          {"value":"default"},{"value":"opus"}
        ]}}}
        """,
        "opus")]
    [InlineData(
        """
        {"type":"control_response","response":{"subtype":"success","request_id":"kncode-models","response":{"models":[
          {"value":"   "},{"value":"sonnet"}
        ]}}}
        """,
        "sonnet")]
    [InlineData(
        """
        {"type":"control_response","response":{"subtype":"success","request_id":"kncode-models","response":{"models":[
          {"value":"opus"},{"value":"Opus"},{"value":"sonnet"}
        ]}}}
        """,
        "opus,sonnet")]
    public void Read_SkippedValues_LeavesThemOut(string answer, string expected)
    {
        var details = ClaudeModelListing.Read(JsonNode.Parse(answer))!;

        details.Select(model => model.Value).ShouldBe(expected.Split(','));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData(
        """
        {"type":"system","response":{"subtype":"success","request_id":"kncode-models","response":{"models":[{"value":"opus"}]}}}
        """)]
    [InlineData(
        """
        {"type":"control_response","response":{"subtype":"error","request_id":"kncode-models","response":{"models":[{"value":"opus"}]}}}
        """)]
    [InlineData(
        """
        {"type":"control_response","response":{"subtype":"success","request_id":"other","response":{"models":[{"value":"opus"}]}}}
        """)]
    [InlineData(
        """
        {"type":"control_response","response":{"subtype":"success","request_id":"kncode-models","response":{}}}
        """)]
    [InlineData(
        """
        {"type":"control_response","response":{"subtype":"success","request_id":"kncode-models","response":{"models":"opus"}}}
        """)]
    [InlineData(
        """
        {"type":"control_response","response":{"subtype":"success","request_id":"kncode-models","response":{"models":[]}}}
        """)]
    [InlineData(
        """
        {"type":"control_response","response":{"subtype":"success","request_id":"kncode-models","response":{"models":[{"value":"default"}]}}}
        """)]
    public void Read_UnusableAnswer_GivesNothing(string answer)
    {
        ClaudeModelListing.Read(JsonNode.Parse(answer)).ShouldBeNull();
    }
}
