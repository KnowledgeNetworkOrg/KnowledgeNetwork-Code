using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>Reading a run block back out of a pull request's description, which a person may have edited.</summary>
public sealed class RunBlockReaderTests
{
    private const string Step =
        """{"key":"step-plan-1","name":"plan","kind":"Plan","state":"done","round":1}""";

    [Fact]
    public void Read_AccountAboveQuotesTheMarker_ReadsTheBlockAtTheEnd()
    {
        // An assumption is quoted word for word above the block, and one about this feature names its marker.
        var description = $$"""
            ## Assumptions

            - The block starts with `<!-- kn-code-run v1` and nothing else.

            <!-- kn-code-run v1
            {"v":1,"steps":[{{Step}}]}
            -->
            """;

        var block = RunBlockReader.Read(description);

        Assert.Equal("step-plan-1", Assert.Single(block!.Steps).Key);
    }

    [Theory]
    [InlineData("""{"v":1,"steps":null}""")]
    [InlineData("""{"v":1,"steps":[null]}""")]
    [InlineData("""{"v":1,"steps":[{"key":null,"name":"plan","kind":"Plan","state":"done"}]}""")]
    [InlineData("""{"v":1,"steps":[{"key":"step-plan-1","name":"plan","kind":"Plan","state":null}]}""")]
    [InlineData("""{"v":1,"steps":[],"assumptions":null}""")]
    [InlineData("""{"v":1,"steps":[],"assumptions":[null]}""")]
    [InlineData("""{"v":1,"steps":[],"review":{"verdict":"PASS","mustFix":null}}""")]
    public void Read_EditedToHoldANull_ReadsNothing(string json)
    {
        // A JSON null gets past `required`, and the card would draw a step with no key or state.
        Assert.Null(RunBlockReader.Read($"<!-- kn-code-run v1\n{json}\n-->"));
    }

    [Theory]
    [InlineData("""{"v":2,"steps":[]}""")]
    [InlineData("""{"v":1,"steps":[""")]
    [InlineData("")]
    public void Read_UnknownVersionOrBrokenJson_ReadsNothing(string json)
    {
        Assert.Null(RunBlockReader.Read($"<!-- kn-code-run v1\n{json}\n-->"));
    }
}
