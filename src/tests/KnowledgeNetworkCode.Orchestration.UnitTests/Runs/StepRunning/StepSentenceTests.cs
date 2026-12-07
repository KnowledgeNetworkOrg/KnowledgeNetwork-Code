using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>The sentence the board shows for a step, built from the run and the reply alone.</summary>
public sealed partial class StepSentenceTests
{
    [Theory]
    [InlineData("4. Verify: not run — needs a browser")]
    [InlineData("10) Verify: not run — needs a browser")]
    [InlineData("(4) Verify: not run — needs a browser")]
    [InlineData("- **Verify:** not run — needs a browser")]
    [InlineData("* **Verify:** not run — needs a browser")]
    [InlineData("• Verify: not run — needs a browser")]
    [InlineData("**Verify**: not run — needs a browser")]
    [InlineData("*Verify:* not run — needs a browser")]
    [InlineData("`Verify:` not run — needs a browser")]
    [InlineData("### Verify: not run — needs a browser")]
    [InlineData("4. Verify:\n   not run — needs a browser")]
    public void Explain_CheckPassingWithAVerifyLine_SaysItBesideThePass(string verifyLine)
    {
        Sentences.PassingCheck($"3. dotnet build\nLeft out: nothing\n{verifyLine}")
            .ShouldBe("The build and tests passed. Verify: not run — needs a browser.");
    }

    [Theory]
    [InlineData("dotnet build")]
    [InlineData("dotnet build\nLeft out: nothing\n4. Verify:")]
    [InlineData("dotnet build\nThe plan had a Verify: line I skipped")]
    public void Explain_CheckPassingWithNoReadableVerifyLine_SaysItWasNotReported(string reply)
    {
        Sentences.PassingCheck(reply)
            .ShouldBe("The build and tests passed. Verify: not reported.");
    }

    [Fact]
    public void Explain_CheckVerifyLineSaidTwice_SaysTheLastOne()
    {
        Sentences.PassingCheck("Verify: npm run build\nLeft out: nothing\n4. Verify: ran — passed")
            .ShouldBe("The build and tests passed. Verify: ran — passed.");
    }

    [Fact]
    public void Explain_CheckVerifyLineFollowedByTheNextNumberedItem_DoesNotTakeItForItsWords()
    {
        Sentences.PassingCheck("4. Verify:\n5. dotnet test")
            .ShouldBe("The build and tests passed. Verify: not reported.");
    }

    [Fact]
    public void Explain_CheckBlocked_SaysWhatStoppedItOutsideTheChange()
    {
        Sentences.Say(
                Sentences.CheckStep,
                Sentences.Succeeded("BLOCKED: Windows blocked the test host."),
                new StepJudgement(false, false, "Windows blocked the test host."),
                CheckVerdict.Blocked)
            .ShouldBe(
                "The check was blocked by something outside the change: Windows blocked the test host.");
    }

    [Fact]
    public void Explain_AnswerOnASecondAsk_WithAPressSaysSo()
    {
        Sentences.PassingCheck("Verify: ran — passed", askedAgain: true)
            .ShouldBe("The build and tests passed. The answer came on a second ask. Verify: ran — passed.");
    }

    [Fact]
    public void Explain_SecondAskWithNoPress_DoesNotSayItCameOnOne()
    {
        Sentences.Say(
                Sentences.CheckStep,
                Sentences.Succeeded("dotnet test") with { AskedAgain = true },
                new StepJudgement(false, false, "the check finished without pressing its answer"),
                checkVerdict: null)
            .ShouldBe("The check step failed: the check finished without pressing its answer.");
    }

    [Fact]
    public void Explain_ReviewThatPressedThenFailedOnTheSecondAsk_DoesNotSayItCameOnOne()
    {
        Sentences.Say(
                Sentences.ReviewStep,
                new WatchedAgent { Outcome = AgentOutcome.Failed, Message = "The agent crashed.", AskedAgain = true },
                new StepJudgement(false, false, "the agent crashed"),
                checkVerdict: null,
                role: StepRole.Review,
                reviewVerdict: ReviewVerdict.Revise)
            .ShouldBe("The review step failed: the agent crashed.");
    }

    [Fact]
    public void Explain_CheckVerifyLineWithItsWordsOnAnUnnumberedNextLine_TakesThem()
    {
        Sentences.PassingCheck("dotnet build\n4. Verify:\n4.5 seconds, all green")
            .ShouldBe("The build and tests passed. Verify: 4.5 seconds, all green.");
    }

    [Fact]
    public void Explain_StoppedAfterTheSecondAsk_SaysItWasAskedOnceMore()
    {
        Sentences.Say(
                Sentences.CheckStep,
                new WatchedAgent { Outcome = AgentOutcome.TimedOut, AskedAgain = true, Duration = TimeSpan.FromMinutes(12) },
                new StepJudgement(false, false, "timed out"),
                checkVerdict: null)
            .ShouldBe("The agent was asked once more for its answer and was stopped after 10 minutes without finishing.");
    }

    [Fact]
    public void Explain_StoppedAfterItsOwnLimit_SaysHowLong()
    {
        Sentences.Say(
                Sentences.CheckStep,
                new WatchedAgent { Outcome = AgentOutcome.TimedOut, Duration = TimeSpan.FromMinutes(5) },
                new StepJudgement(false, false, "timed out"),
                checkVerdict: null)
            .ShouldBe("The agent was stopped after 5 minutes without finishing.");
    }

    [Fact]
    public void Explain_OutOfAllowance_SaysNothingIsWrongWithTheWork()
    {
        Sentences.Say(
                Sentences.CheckStep,
                new WatchedAgent { Outcome = AgentOutcome.OutOfAllowance },
                new StepJudgement(false, false, null),
                checkVerdict: null)
            .ShouldBe(
                "Interrupted because the account's allowance ran out. Nothing is wrong with the work;"
                + " retry the run once the allowance resets.");
    }

    [Fact]
    public void Explain_CouldNotRun_SaysItCouldNotBeStarted()
    {
        Sentences.Say(
                Sentences.CheckStep,
                new WatchedAgent { Outcome = AgentOutcome.CouldNotRun, Message = "the CLI is missing" },
                new StepJudgement(false, false, null),
                checkVerdict: null)
            .ShouldBe("The agent could not be started: the CLI is missing");
    }

    [Fact]
    public void Explain_FailedWithAReason_SaysTheStepFailedForIt()
    {
        Sentences.Say(
                Sentences.ReviewStep,
                Sentences.Succeeded("I had a look around."),
                new StepJudgement(false, false, "the reviewer finished without giving a verdict"),
                checkVerdict: null,
                role: StepRole.Review)
            .ShouldBe("The review step failed: the reviewer finished without giving a verdict.");
    }

    [Fact]
    public void Explain_FailedWithAReasonEndingInAnEllipsis_AddsNoFullStop()
    {
        Sentences.Say(
                Sentences.ReviewStep,
                Sentences.Succeeded("I had a look around."),
                new StepJudgement(false, false, "the reviewer ran out of room to say why\u2026"),
                checkVerdict: null,
                role: StepRole.Review)
            .ShouldBe("The review step failed: the reviewer ran out of room to say why\u2026");
    }

    [Fact]
    public void Explain_FailedWithNoReason_SaysTheRepliesFirstLine()
    {
        Sentences.Say(
                Sentences.ReviewStep,
                Sentences.Succeeded("I had a look around.\nThe code seems fine."),
                new StepJudgement(false, false, null),
                checkVerdict: null,
                role: StepRole.Review)
            .ShouldBe("The review step failed: I had a look around.");
    }

    [Fact]
    public void Explain_FailedOnTheSecondAsk_SaysTheAnswerCameOnOne()
    {
        Sentences.Say(
                Sentences.CheckStep,
                Sentences.Succeeded("FAIL\nReaderTests fails.") with { AskedAgain = true },
                new StepJudgement(false, false, "ReaderTests fails."),
                CheckVerdict.Fail)
            .ShouldBe("The check step failed: ReaderTests fails. The answer came on a second ask.");
    }

    [Fact]
    public void Explain_Plan_SaysWhenItWroteIt()
    {
        Sentences.Say(
                Sentences.PlanStep,
                Sentences.Succeeded("1. Read the card.") with { Duration = TimeSpan.FromSeconds(9) },
                new StepJudgement(true, false, null),
                checkVerdict: null,
                role: StepRole.Plan)
            .ShouldBe("Read the card and wrote a plan in 9s.");
    }

    [Fact]
    public void Explain_Review_SaysItsVerdict()
    {
        Sentences.Say(
                Sentences.ReviewStep,
                Sentences.Succeeded("Must fix: none.") with { Duration = TimeSpan.FromSeconds(3) },
                new StepJudgement(true, false, null),
                checkVerdict: null,
                role: StepRole.Review,
                reviewVerdict: ReviewVerdict.Pass)
            .ShouldBe("Reviewed the change in 3s: PASS.");
    }

    [Fact]
    public void Explain_Edit_ReportsItsSize()
    {
        Sentences.Say(
                Sentences.EditStep,
                Sentences.Succeeded("Added a reader.") with { Duration = TimeSpan.FromSeconds(4) },
                new StepJudgement(true, true, null),
                checkVerdict: null,
                role: StepRole.Change,
                size: new DiffSize(1, 3, 0))
            .ShouldBe("Changed 1 file, 3 lines added and 0 removed in 4s.");
    }

    [Fact]
    public void Explain_PassingCheckThatAlsoChangedFiles_SaysSoBesideThePass()
    {
        Sentences.Say(
                Sentences.CheckStep,
                Sentences.Succeeded("Verify: ran — passed"),
                new StepJudgement(true, false, null),
                CheckVerdict.Pass,
                size: new DiffSize(1, 2, 0))
            .ShouldBe(
                "The build and tests passed, after also changing 1 file, 2 lines added and 0 removed."
                + " Verify: ran — passed.");
    }

    private static class Sentences
    {
        public static RunStep CheckStep => Step(RunStepKind.Check, "Check");

        public static RunStep ReviewStep => Step(RunStepKind.Review, "Review");

        public static RunStep PlanStep => Step(RunStepKind.Plan, "Plan");

        public static RunStep EditStep => Step(RunStepKind.Edit, "Edit");

        public static WatchedAgent Succeeded(string message) =>
            new() { Outcome = AgentOutcome.Succeeded, Message = message };

        public static string PassingCheck(string reply, bool askedAgain = false) =>
            Say(
                CheckStep,
                Succeeded(reply) with { AskedAgain = askedAgain },
                new StepJudgement(true, false, null),
                CheckVerdict.Pass,
                role: StepRole.Check);

        public static string Say(
            RunStep step,
            WatchedAgent watched,
            StepJudgement verdict,
            CheckVerdict? checkVerdict,
            StepRole? role = null,
            DiffSize? size = null,
            ReviewVerdict? reviewVerdict = null,
            string? commit = null) =>
            StepSentence.Explain(
                step,
                watched,
                verdict,
                checkVerdict,
                size ?? DiffSize.Nothing,
                commit,
                role ?? StepRole.Check,
                touchedFiles: false,
                reviewVerdict);

        private static RunStep Step(RunStepKind kind, string name) => new()
        {
            Name = name,
            Kind = kind,
            Performer = Workflow.PerformerOf(kind),
        };
    }
}
