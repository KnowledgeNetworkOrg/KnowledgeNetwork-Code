using KnowledgeNetwork.Orchestration.Runs.PullRequestText;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.PullRequestText;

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

        block!.Steps.ShouldHaveSingleItem().Key.ShouldBe("step-plan-1");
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
        RunBlockReader.Read($"<!-- kn-code-run v1\n{json}\n-->").ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"v":2,"steps":[]}""")]
    [InlineData("""{"v":1,"steps":[""")]
    [InlineData("")]
    public void Read_UnknownVersionOrBrokenJson_ReadsNothing(string json)
    {
        RunBlockReader.Read($"<!-- kn-code-run v1\n{json}\n-->").ShouldBeNull();
    }
}
