using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Buttons;

public sealed class VerdictButtonTests
{
    [Theory]
    [InlineData("PASS", ReviewVerdict.Pass)]
    [InlineData("minor", ReviewVerdict.Minor)]
    [InlineData("Revise", ReviewVerdict.Revise)]
    public void Read_EachWordInAnyCase_ReturnsItsVerdict(string said, ReviewVerdict verdict) =>
        VerdictButton.Read(said).ShouldBe(verdict);

    [Fact]
    public void Description_Always_SaysPassAllowsNits() =>
        VerdictButton.Description.ShouldContain(
            "PASS: no Must fix and no Optional finding; Nits may remain.", Case.Sensitive);

    [Theory]
    [InlineData("APPROVE")]
    [InlineData("")]
    [InlineData(null)]
    public void Read_AnythingElse_ReturnsNull(string? said) => VerdictButton.Read(said).ShouldBeNull();
}
