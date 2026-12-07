using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

/// <summary>The sentence a run stops at before it runs a card written outside the repository.</summary>
public sealed class RunWalkingTests
{
    [Fact]
    public void OutsideCardSentence_AWrittenCardWhoseTextIsUnchanged_NamesTheWriterAndAllowOrDrop() =>
        RunWalking.OutsideCardSentence(Brief("someone"), edited: false).ShouldBe(
            "This card was opened by someone, who is outside the repository. "
            + "Allow runs it as it reads now. Drop ends the run.");

    [Fact]
    public void OutsideCardSentence_AWrittenCardEditedAfterTheAllow_SaysTheTextChanged() =>
        RunWalking.OutsideCardSentence(Brief("someone"), edited: true).ShouldBe(
            "This card was opened by someone, who is outside the repository, and its text changed after you allowed it. "
            + "Allow runs it as it reads now. Drop ends the run.");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void OutsideCardSentence_NoWriter_SaysTheAccountNoLongerExists(string? writer) =>
        RunWalking.OutsideCardSentence(Brief(writer), edited: false).ShouldBe(
            "This card was opened by an account that no longer exists, who is outside the repository. "
            + "Allow runs it as it reads now. Drop ends the run.");

    private static TaskBrief Brief(string? writer) => new()
    {
        Repository = "someone/some-repo",
        Title = "The card",
        CardWriter = writer,
        WrittenByTrustedWriter = false,
    };
}
