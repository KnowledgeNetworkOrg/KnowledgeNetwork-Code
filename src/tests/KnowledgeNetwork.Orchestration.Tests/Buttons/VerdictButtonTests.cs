using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Buttons;

public sealed class VerdictButtonTests
{
    [Theory]
    [InlineData("PASS", ReviewVerdict.Pass)]
    [InlineData("minor", ReviewVerdict.Minor)]
    [InlineData("Revise", ReviewVerdict.Revise)]
    public void Read_EachWordInAnyCase_ReturnsItsVerdict(string said, ReviewVerdict verdict) =>
        VerdictButton.Read(said).ShouldBe(verdict);

    [Theory]
    [InlineData("APPROVE")]
    [InlineData("")]
    [InlineData(null)]
    public void Read_AnythingElse_ReturnsNull(string? said) => VerdictButton.Read(said).ShouldBeNull();
}
