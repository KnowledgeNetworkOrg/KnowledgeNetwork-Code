using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

/// <summary>
/// The newest answered outside-card concern decides whether the text a run holds may be handed to an
/// agent: an Allow for exactly that version, a Drop, or a reason to ask again.
/// </summary>
public sealed class OutsideCardApprovalTests
{
    private const string Version = "0123456789abcdef";

    [Fact]
    public void Of_NoConcern_IsNotAskedYet() =>
        OutsideCardApproval.Of(RunOf(), Version).ShouldBe(OutsideCardApprovalResult.NotAskedYet);

    [Fact]
    public void Of_ConcernAskedButUnanswered_IsNotAskedYet() =>
        OutsideCardApproval.Of(RunOf(Concern(null)), Version).ShouldBe(OutsideCardApprovalResult.NotAskedYet);

    [Fact]
    public void Of_AllowedForThisVersion_IsAllowed() =>
        OutsideCardApproval.Of(RunOf(Concern(DecideAnswer.Allow)), Version)
            .ShouldBe(OutsideCardApprovalResult.Allowed);

    [Fact]
    public void Of_AllowedForAnEarlierVersion_IsEditedSinceAllowed() =>
        OutsideCardApproval.Of(RunOf(Concern(DecideAnswer.Allow, "an-earlier-version")), Version)
            .ShouldBe(OutsideCardApprovalResult.EditedSinceAllowed);

    [Fact]
    public void Of_DroppedForThisVersion_IsDropped() =>
        OutsideCardApproval.Of(RunOf(Concern(DecideAnswer.Drop)), Version)
            .ShouldBe(OutsideCardApprovalResult.Dropped);

    [Fact]
    public void Of_DroppedForAnEarlierVersion_IsNotAskedYet() =>
        OutsideCardApproval.Of(RunOf(Concern(DecideAnswer.Drop, "an-earlier-version")), Version)
            .ShouldBe(OutsideCardApprovalResult.NotAskedYet);

    [Fact]
    public void Of_AllowedThenDroppedLater_IsDropped() =>
        OutsideCardApproval.Of(
                RunWith(Concern(DecideAnswer.Allow), Concern(DecideAnswer.Drop)),
                Version)
            .ShouldBe(OutsideCardApprovalResult.Dropped);

    [Theory]
    [InlineData(false, null, null)]
    [InlineData(false, DecideAnswer.Allow, null)]
    [InlineData(true, DecideAnswer.Drop, null)]
    [InlineData(false, DecideAnswer.Drop, DecideAnswer.Allow)]
    [InlineData(true, DecideAnswer.Allow, DecideAnswer.Drop)]
    public void NewestAnswerIsDrop_NewestAnsweredConcernDecides_IsItsAnswer(
        bool expected, DecideAnswer? first, DecideAnswer? second)
    {
        var concerns = new[] { first, second }
            .OfType<DecideAnswer>()
            .Select(answer => Concern(answer))
            .ToArray();

        OutsideCardApproval.NewestAnswerIsDrop(RunOf(concerns)).ShouldBe(expected);
    }

    [Fact]
    public void ForAgents_TrustedCard_ReturnsTheBriefUnchanged()
    {
        var brief = Brief() with { WrittenByTrustedWriter = true };

        OutsideCardApproval.ForAgents(RunOf(), brief).ShouldBeSameAs(brief);
    }

    [Fact]
    public void ForAgents_OutsideCardNotAllowed_WithholdsTitleBodyAndComments()
    {
        var brief = Brief();

        var withheld = OutsideCardApproval.ForAgents(RunOf(), brief);

        withheld.Title.ShouldBe("(withheld)");
        withheld.Body.ShouldBe(
            "(This card was written by someone outside the repository, and its text changed after the person allowed it, so it is not shown.)");
        withheld.Comments.ShouldBeEmpty();
        withheld.WrittenByTrustedWriter.ShouldBeFalse();
    }

    [Fact]
    public void ForAgents_OutsideCardAllowedForThisVersion_ReturnsTheBriefUnchanged()
    {
        var brief = Brief();

        OutsideCardApproval.ForAgents(RunOf(Concern(DecideAnswer.Allow, brief.CardVersion)), brief)
            .ShouldBeSameAs(brief);
    }

    private static TaskBrief Brief() => new()
    {
        Repository = "someone/some-repo",
        Title = "The title",
        Body = "The body.",
        WrittenByTrustedWriter = false,
        Comments = [],
    };

    private static PauseConcern Concern(DecideAnswer? answer, string? version = Version) => new()
    {
        Id = "1.1",
        Kind = PauseConcernKind.OutsideCard,
        Sentence = "A card from outside.",
        CardVersion = version,
        Answer = answer,
    };

    private static Run RunOf(params PauseConcern[] concerns) => RunWith(concerns);

    private static Run RunWith(params PauseConcern[] concerns) => new()
    {
        Id = "aaaaaaaa",
        Repository = "someone/some-repo",
        CardTitle = "The card",
        StartedAt = DateTimeOffset.UtcNow,
        Steps =
        [
            .. concerns.Select((concern, index) => new RunStep
            {
                Id = index + 1,
                Name = LoopRules.DecisionName,
                Kind = RunStepKind.Approve,
                Performer = RunPerformer.Person,
                Origin = RunStepOrigin.OutsideCard,
                Concerns = [concern],
            }),
        ],
    };
}
