using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>What a Fix is handed: the review or check it answers, and the findings it may press.</summary>
public sealed partial class StepInstructionsTests
{
    [Fact]
    public async Task PromptAsync_FixAfterCheck_SendsTheFixAfterCheckPrompt()
    {
        var run = Build(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .WithStep(4, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = CheckFailure("ReaderTests fails."),
            });

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, ReviewWords)
            .Sealed(4, CheckWords);

        var prompt = await scenario.PromptAsync(5);

        prompt.ShouldBe(AgentPrompts.FixAfterCheck(
            Brief, CheckWords, findings: FindingsLedger.ForStep(scenario.Run, 5)));
        prompt.ShouldNotContain(ReviewWords, Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_TestFixOfTheReviewBlock_IsToldAReviewFollows()
    {
        var run = Build(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Check().InsertedBy(RunStepOrigin.ReviewLoop, 1).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Edit().Named("Fix").InsertedBy(RunStepOrigin.ReviewLoop, 2).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Check().InsertedBy(RunStepOrigin.ReviewLoop, 2).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Land())
            .WithStep(4, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = CheckFailure("ReaderTests fails."),
            });

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, ReviewWords)
            .Sealed(4, CheckWords);

        var prompt = await scenario.PromptAsync(5);

        prompt.ShouldBe(AgentPrompts.FixAfterCheck(
            Brief,
            CheckWords,
            findings: FindingsLedger.ForStep(scenario.Run, 5),
            reviewFollows: true));
    }

    [Fact]
    public async Task PromptAsync_FixAfterAFlaggedFix_SendsTheFixPrompt()
    {
        var answer = "Leave the test alone.";
        var run = Build(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, ReviewWords)
            .Sealed(4, "FLAG: test-contract: may I change the promised test?")
            .Sealed(5, answer);

        var prompt = await scenario.PromptAsync(6);

        prompt.ShouldBe(AgentPrompts.Fix(Brief, PlanWords, ReviewWords, answer));
        prompt.ShouldNotContain("may I change the promised test?", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_FixAfterACheck_HandsOnlyTheChecksFailures()
    {
        var run = Build(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .WithStep(3, step => step with { Findings = Reported("R1-1") })
            .WithStep(4, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = CheckFailure("ReaderTests fails."),
            });

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, ReviewWords)
            .Sealed(4, CheckWords);

        var prompt = await scenario.PromptAsync(5);

        prompt.ShouldBe(AgentPrompts.FixAfterCheck(
            Brief, CheckWords, findings: FindingsLedger.ForStep(scenario.Run, 5)));
        prompt.ShouldContain("C0-1", Case.Sensitive);
        prompt.ShouldNotContain("R1-1", Case.Sensitive);
    }
}
