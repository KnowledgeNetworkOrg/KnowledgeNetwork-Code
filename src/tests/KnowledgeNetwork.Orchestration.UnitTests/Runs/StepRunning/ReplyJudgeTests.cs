using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.StepRunning;

public sealed partial class ReplyJudgeTests
{
    public static TheoryData<StepRole> Roles
    {
        get
        {
            var roles = new TheoryData<StepRole>();

            foreach (var role in Enum.GetValues<StepRole>())
            {
                roles.Add(role);
            }

            return roles;
        }
    }

    [Theory]
    [MemberData(nameof(Roles))]
    public void Judge_EachRole_GivesAJudgementWithoutThrowing(StepRole role)
    {
        var watched = new WatchedAgent
        {
            Outcome = AgentOutcome.Succeeded,
            Message = "1. Done.\nAssumptions: none",
        };

        var judged = ReplyJudge.Judge(
            role,
            watched,
            touchedFiles: true,
            pressed: ReviewVerdict.Pass,
            checkVerdict: CheckVerdict.Pass);

        judged.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("FLAG: scope: Does this change also touch the caller?", "scope", "Does this change also touch the caller?")]
    [InlineData("4. FLAG: scope: Should the caller change too?", "scope", "Should the caller change too?")]
    [InlineData("- FLAG: scope: Should the caller change too?", "scope", "Should the caller change too?")]
    [InlineData("**FLAG:** scope: Should the caller change too?", "scope", "Should the caller change too?")]
    [InlineData("`FLAG: scope: Should the caller change too?`", "scope", "Should the caller change too?")]
    [InlineData("FLAG: something-else: a question?", "ambiguous", "a question?")]
    [InlineData("FLAG: a question with no category", "ambiguous", "a question with no category")]
    public void FlagOf_ALineOfItsOwn_ReadsItsCategoryAndQuestion(string line, string category, string question)
    {
        var flag = ReplyJudge.FlagOf($"Must fix: none.\n\n{line}");

        flag.ShouldNotBeNull();
        flag.Category.ShouldBe(category);
        flag.Question.ShouldBe(question);
    }

    [Theory]
    [InlineData("FLAG: none")]
    [InlineData("FLAG: None.")]
    [InlineData("4. FLAG: n/a")]
    [InlineData("**FLAG:** none")]
    [InlineData("FLAG:")]
    public void FlagOf_SaysThereIsNothingToFlag_ReadsNoFlag(string line)
    {
        ReplyJudge.FlagOf($"Must fix: none.\n\n{line}").ShouldBeNull();
    }

    [Theory]
    [InlineData("Must fix:\n1. src/Reader.cs:2 does not buffer. (again)", true)]
    [InlineData("**Must fix:**\n1. src/Reader.cs:2 does not buffer. (again)", true)]
    [InlineData("## Must fix:\n1. src/Reader.cs:2 does not buffer. (again)", true)]
    [InlineData("**Must fix**\n1. src/Reader.cs:2 does not buffer. (again)", true)]
    [InlineData("Must fix: none.\n\nOptional:\n1. Consider buffering the reader (again).", false)]
    [InlineData("Must fix:\n1. src/Reader.cs:2 does not buffer.\n\nAssumptions: the cache is shared (again).", false)]
    public void NoProgressIn_MarkOnAMustFixFinding_ReadsIt(string reply, bool expected)
    {
        ReplyJudge.NoProgressIn(reply).ShouldBe(expected);
    }

    [Fact]
    public void Judge_CheckPass_SucceedsAndStagesNothing()
    {
        Replies.Judged(StepRole.Check, Replies.Succeeded(Replies.Message), touchedFiles: false, checkVerdict: CheckVerdict.Pass)
            .ShouldBe(new StepJudgement(true, false, null));
    }

    [Fact]
    public void Judge_CheckFailWithAFailure_IsNamedByIt()
    {
        Replies.Judged(
                StepRole.Check,
                Replies.Succeeded(Replies.Message),
                touchedFiles: false,
                checkVerdict: CheckVerdict.Fail,
                failures: [Replies.Failure("Two tests in the reader suite broke.")])
            .ShouldBe(new StepJudgement(false, false, "Two tests in the reader suite broke."));
    }

    [Fact]
    public void Judge_CheckFailWithNoFailure_SaysItNamedNoFailure()
    {
        Replies.Judged(StepRole.Check, Replies.Succeeded(Replies.Message), touchedFiles: false, checkVerdict: CheckVerdict.Fail, failures: [])
            .ShouldBe(new StepJudgement(false, false, "it named no failure"));
    }

    [Fact]
    public void Judge_CheckFailWithOnlyTheRunnersStandIn_SaysItNamedNoFailure()
    {
        // The runner adds the stand-in failure before it judges, so this is the list Judge really gets.
        Replies.Judged(
                StepRole.Check,
                Replies.Succeeded(Replies.Message),
                touchedFiles: false,
                checkVerdict: CheckVerdict.Fail,
                failures: [Replies.Failure(ReplyJudge.UnnamedFailure)])
            .ShouldBe(new StepJudgement(false, false, "it named no failure"));
    }

    [Fact]
    public void Judge_CheckBlockedWithAReason_SaysWhy()
    {
        Replies.Judged(
                StepRole.Check,
                Replies.Succeeded(Replies.Message),
                touchedFiles: false,
                checkVerdict: CheckVerdict.Blocked,
                blockedLine: "Windows blocked the test host.")
            .ShouldBe(new StepJudgement(false, false, "Windows blocked the test host."));
    }

    [Fact]
    public void Judge_CheckBlockedAtLength_CutsTheReason()
    {
        var reason = new string('x', 400);

        Replies.Judged(
                StepRole.Check,
                Replies.Succeeded(Replies.Message),
                touchedFiles: false,
                checkVerdict: CheckVerdict.Blocked,
                blockedLine: reason)
            .Because.ShouldBe(new string('x', 200) + "\u2026");
    }

    [Fact]
    public void Judge_CheckBlockedWithNoLine_SaysItGaveNoReason()
    {
        Replies.Judged(StepRole.Check, Replies.Succeeded(Replies.Message), touchedFiles: false, checkVerdict: CheckVerdict.Blocked, blockedLine: " ")
            .ShouldBe(new StepJudgement(false, false, "it gave no reason"));
    }

    [Fact]
    public void Judge_CheckPressesNothing_FailsWithoutAVerdict()
    {
        Replies.Judged(StepRole.Check, Replies.Succeeded("PASS\ndotnet build"), touchedFiles: false)
            .ShouldBe(new StepJudgement(false, false, "the check finished without pressing its answer"));
    }

    [Fact]
    public void Judge_ReviewPressed_Succeeds()
    {
        Replies.Judged(StepRole.Review, Replies.Succeeded(Replies.Message), touchedFiles: false, pressed: ReviewVerdict.Revise)
            .ShouldBe(new StepJudgement(true, false, null));
    }

    [Fact]
    public void Judge_ReviewNotPressed_FailsWithoutAVerdict()
    {
        Replies.Judged(StepRole.Review, Replies.Succeeded(Replies.Message), touchedFiles: false)
            .ShouldBe(new StepJudgement(false, false, "the reviewer finished without giving a verdict"));
    }

    [Fact]
    public void Judge_ChangeTouchingFiles_SucceedsAndStagesEverything()
    {
        Replies.Judged(StepRole.Change, Replies.Succeeded(Replies.Message), touchedFiles: true)
            .ShouldBe(new StepJudgement(true, true, null));
    }

    [Fact]
    public void Judge_ChangeTouchingNothing_FailsAndStillStagesEverything()
    {
        Replies.Judged(StepRole.Change, Replies.Succeeded(Replies.Message), touchedFiles: false)
            .ShouldBe(new StepJudgement(false, true, "the agent finished but changed no files"));
    }

    [Fact]
    public void Judge_PlanWithWords_Succeeds()
    {
        Replies.Judged(StepRole.Plan, Replies.Succeeded(Replies.Message), touchedFiles: false)
            .ShouldBe(new StepJudgement(true, false, null));
    }

    [Fact]
    public void Judge_PlanWithNoWords_FailsAndStagesNothing()
    {
        Replies.Judged(StepRole.Plan, Replies.Succeeded(""), touchedFiles: false)
            .ShouldBe(new StepJudgement(false, false, "the agent produced no plan"));
    }

    [Theory]
    [InlineData(StepRole.Plan)]
    [InlineData(StepRole.Review)]
    [InlineData(StepRole.SecondReview)]
    [InlineData(StepRole.Check)]
    public void Judge_AgentThatDidNotSucceed_StagesNothing(StepRole role)
    {
        Replies.Judged(role, Replies.Failed(Replies.Message), touchedFiles: true, checkVerdict: CheckVerdict.Pass, pressed: ReviewVerdict.Pass)
            .ShouldBe(new StepJudgement(false, false, null));
    }

    [Fact]
    public void Judge_AnEditThatDidNotSucceed_StillStagesEverything()
    {
        Replies.Judged(StepRole.Change, Replies.Failed(Replies.Message), touchedFiles: true)
            .ShouldBe(new StepJudgement(false, true, null));
    }

    [Fact]
    public void WithUnnamedFailure_FailWithNoFailure_AddsOneUnnamedFailure()
    {
        var pressed = ReplyJudge.WithUnnamedFailure(new StepFindings(), CheckVerdict.Fail);

        var report = pressed.Reports.ShouldHaveSingleItem();

        report.Failure.ShouldBe(ReplyJudge.UnnamedFailure);
        report.Bucket.ShouldBe(FindingBucket.MustFix);
    }

    [Fact]
    public void WithUnnamedFailure_FailWithAFailure_LeavesItAlone()
    {
        var pressed = new StepFindings { Reports = [Replies.Failure("ReaderTests.Buffers")] };

        ReplyJudge.WithUnnamedFailure(pressed, CheckVerdict.Fail).ShouldBe(pressed);
    }

    [Theory]
    [InlineData(CheckVerdict.Blocked)]
    [InlineData(null)]
    public void WithUnnamedFailure_BlockedOrNoVerdict_AddsNothing(CheckVerdict? verdict)
    {
        ReplyJudge.WithUnnamedFailure(new StepFindings(), verdict).Reports.ShouldBeEmpty();
    }

    [Fact]
    public void WithUnnamedFailure_Pass_AddsNothing()
    {
        ReplyJudge.WithUnnamedFailure(new StepFindings(), CheckVerdict.Pass).Reports.ShouldBeEmpty();
    }

    private static class Replies
    {
        public const string Message = "1. Done.\nAssumptions: none";

        public static WatchedAgent Succeeded(string message) =>
            new() { Outcome = AgentOutcome.Succeeded, Message = message };

        public static WatchedAgent Failed(string message) =>
            new() { Outcome = AgentOutcome.Failed, Message = message };

        public static FindingReport Failure(string failure) => new()
        {
            Bucket = FindingBucket.MustFix,
            What = failure,
            Failure = failure,
        };

        public static StepJudgement Judged(
            StepRole role,
            WatchedAgent watched,
            bool touchedFiles,
            ReviewVerdict? pressed = null,
            CheckVerdict? checkVerdict = null,
            string? blockedLine = null,
            IReadOnlyList<FindingReport>? failures = null) =>
            ReplyJudge.Judge(role, watched, touchedFiles, pressed, checkVerdict, blockedLine, failures);
    }
}
