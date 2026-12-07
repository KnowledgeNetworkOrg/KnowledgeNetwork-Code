using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>The runner's own pure rules: which buttons a job is offered, what a press counts for,
/// what the commit subject says and whether a step's answer has been pressed.</summary>
public sealed partial class AgentStepRunnerTests
{
    [Theory]
    [MemberData(nameof(Parts.ButtonsForEveryRole), MemberType = typeof(Parts))]
    public void ButtonsFor_TheRoleAndLoop_OffersTheSetsTheJobCanAnswer(StepRole role, bool ownedByReviewLoop, ButtonSet? expected)
    {
        AgentStepRunner.ButtonsFor(new StepAssignment(role, null, ownedByReviewLoop)).ShouldBe(expected);
    }

    [Fact]
    public void ButtonsFor_EachSet_HoldsItsButtons()
    {
        Parts.NamesOf(ButtonSet.Verdict).ShouldBe([VerdictButton.Name]);
        Parts.NamesOf(ButtonSet.Review)
            .ShouldBe([VerdictButton.Name, ReportFindingButton.Name, AnswerFindingButton.Name]);
        Parts.NamesOf(ButtonSet.Fix).ShouldBe([AnswerFindingButton.Name]);
        Parts.NamesOf(ButtonSet.Check).ShouldBe([CheckButton.Name, ReportFindingButton.Name]);
    }

    [Theory]
    [InlineData(StepRole.Check, AgentOutcome.Succeeded, CheckVerdict.Pass, true, true)]
    [InlineData(StepRole.Check, AgentOutcome.Succeeded, CheckVerdict.Fail, false, true)]
    [InlineData(StepRole.Check, AgentOutcome.Succeeded, CheckVerdict.Blocked, false, false)]
    [InlineData(StepRole.Check, AgentOutcome.Succeeded, null, true, false)]
    [InlineData(StepRole.Check, AgentOutcome.Failed, CheckVerdict.Pass, true, false)]
    [InlineData(StepRole.Review, AgentOutcome.Succeeded, null, true, true)]
    [InlineData(StepRole.Review, AgentOutcome.Succeeded, null, false, false)]
    [InlineData(StepRole.Review, AgentOutcome.Failed, null, true, false)]
    public void PressesCount_FinishedAgentAndOwnAnswer_CountsThePresses(
        StepRole role,
        AgentOutcome outcome,
        CheckVerdict? checkPressed,
        bool judgedSucceeded,
        bool expected)
    {
        var watched = new WatchedAgent { Outcome = outcome, Message = "words" };
        var judged = new StepJudgement(judgedSucceeded, true, null);

        AgentStepRunner.PressesCount(role, watched, checkPressed, judged).ShouldBe(expected);
    }

    [Theory]
    [InlineData(RunStepKind.Plan, true, null, "Plan")]
    [InlineData(RunStepKind.Plan, false, null, "Failed to plan")]
    [InlineData(RunStepKind.Edit, true, null, "Change")]
    [InlineData(RunStepKind.Edit, false, null, "Failed to change")]
    [InlineData(RunStepKind.Review, true, null, "Review")]
    [InlineData(RunStepKind.Review, false, null, "Failed review")]
    [InlineData(RunStepKind.Check, true, null, "Check")]
    [InlineData(RunStepKind.Check, false, CheckVerdict.Blocked, "Blocked check")]
    [InlineData(RunStepKind.Check, false, CheckVerdict.Fail, "Failed check")]
    [InlineData(RunStepKind.Check, false, null, "Failed check")]
    public void Subject_EachKindAndEnding_SaysWhatTheStepDid(
        RunStepKind kind, bool succeeded, CheckVerdict? checkVerdict, string expected)
    {
        AgentStepRunner.Subject(kind, succeeded, checkVerdict).ShouldBe(expected);
    }

    [Fact]
    public void Answered_ACheck_IsAnsweredByItsCheckPress()
    {
        var buttons = Parts.Buttons(ButtonSet.Check);

        AgentStepRunner.Answered(Parts.CheckStep, buttons).ShouldBeFalse();

        buttons.TryRecordCheck(CheckVerdict.Pass, null);

        AgentStepRunner.Answered(Parts.CheckStep, buttons).ShouldBeTrue();
    }

    [Fact]
    public void Answered_AReview_IsAnsweredByItsVerdict()
    {
        var buttons = Parts.Buttons(ButtonSet.Review);

        AgentStepRunner.Answered(Parts.ReviewStep, buttons).ShouldBeFalse();

        buttons.Record(ReviewVerdict.Pass);

        AgentStepRunner.Answered(Parts.ReviewStep, buttons).ShouldBeTrue();
    }

    [Fact]
    public void Answered_FindingsAlone_AreNotTheAnswer()
    {
        var check = Parts.Buttons(ButtonSet.Check);
        check.Record(Parts.Finding());

        var review = Parts.Buttons(ButtonSet.Review);
        review.Record(Parts.Finding());

        AgentStepRunner.Answered(Parts.CheckStep, check).ShouldBeFalse();
        AgentStepRunner.Answered(Parts.ReviewStep, review).ShouldBeFalse();
    }

    public static class Parts
    {
        public static RunStep CheckStep => Step(RunStepKind.Check);

        public static RunStep ReviewStep => Step(RunStepKind.Review);

        public static TheoryData<StepRole, bool, ButtonSet?> ButtonsForEveryRole
        {
            get
            {
                var rows = new TheoryData<StepRole, bool, ButtonSet?>();

                foreach (var role in Enum.GetValues<StepRole>())
                {
                    rows.Add(role, true, Expected(role, owned: true));
                    rows.Add(role, false, Expected(role, owned: false));
                }

                return rows;
            }
        }

        public static IReadOnlyList<string> NamesOf(ButtonSet set) =>
            [.. ButtonSets.Offered(set).Select(button => button.Name)];

        public static StepButtons Buttons(ButtonSet set) =>
            new(
                new ButtonServer(NullLogger<ButtonServer>.Instance),
                "token",
                "run",
                1,
                "http://127.0.0.1:9/buttons/token/mcp",
                set,
                null);

        public static FindingReport Finding() => new()
        {
            Bucket = FindingBucket.MustFix,
            What = "the reader does not buffer",
        };

#pragma warning disable CS8524 // A new named role must fail to compile here, not quietly offer no buttons.
        private static ButtonSet? Expected(StepRole role, bool owned) => role switch
        {
            StepRole.Plan => null,
            StepRole.Change => null,
            StepRole.Resolve => null,
            StepRole.FixReview => owned ? ButtonSet.Fix : null,
            StepRole.FixCheck => ButtonSet.Fix,
            StepRole.Check => ButtonSet.Check,
            StepRole.Review or StepRole.SecondReview => owned ? ButtonSet.Review : ButtonSet.Verdict,
        };
#pragma warning restore CS8524

        private static RunStep Step(RunStepKind kind) => new()
        {
            Name = kind.ToString(),
            Kind = kind,
            Performer = Workflow.PerformerOf(kind),
        };
    }
}
