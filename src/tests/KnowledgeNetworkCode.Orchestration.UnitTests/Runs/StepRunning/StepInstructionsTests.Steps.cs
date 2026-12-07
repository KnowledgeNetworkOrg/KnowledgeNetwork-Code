using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>
/// What a Check, a Review or an Edit is told, read out of a scripted set of earlier steps' files
/// rather than out of git.
/// </summary>
public sealed partial class StepInstructionsTests
{
    [Fact]
    public async Task PromptAsync_StepsCheckWithAPlan_SendsThePlansText()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var prompt = await new Scenario(run).Sealed(1, PlanWords).PromptAsync(3);

        prompt.ShouldContain("<plan>", Case.Sensitive);
        prompt.ShouldContain(PlanWords, Case.Sensitive);
        prompt.ShouldNotContain("(No plan was recorded for this run.)", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_StepsCheckInTheLoopsNextRound_SendsThePlanToo()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Check(),
            StepBuilder.Edit().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1)
                .InTheBlock(RunStepBlockPart.Tests),
            StepBuilder.Check().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1)
                .InTheBlock(RunStepBlockPart.Tests),
            StepBuilder.Land());

        var prompt = await new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Done.")
            .Sealed(3, "FAIL\nReaderTests fails.")
            .Sealed(4, "1. fixed")
            .PromptAsync(5);

        prompt.ShouldContain("<plan>", Case.Sensitive);
        prompt.ShouldContain(PlanWords, Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_StepsCheckWithoutAPlan_SaysThereWasNone()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Edit(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var prompt = await new Scenario(run).PromptAsync(2);

        prompt.ShouldContain("(No plan was recorded for this run.)", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_StepsReviewWithAPlan_SendsThePlansText()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var prompt = await new Scenario(run).Sealed(1, PlanWords).PromptAsync(3);

        prompt.ShouldContain("<plan>", Case.Sensitive);
        prompt.ShouldContain(PlanWords, Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_StepsReviewWithNoPlanAndNoEditWords_SaysThereWasNeither()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var prompt = await new Scenario(run).WithoutCommit(1).WithoutCommit(2).PromptAsync(3);

        prompt.ShouldContain("(No plan was recorded for this run.)", Case.Sensitive);
        prompt.ShouldContain("(No words from the step before this one.)", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_StepsReviewWithOnlyAnOlderPlan_SaysThereWasNone()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Plan(),
            StepBuilder.Review(),
            StepBuilder.Land());

        var prompt = await new Scenario(run)
            .Sealed(1, PlanWords)
            .WithoutCommit(2)
            .PromptAsync(3);

        prompt.ShouldNotContain(PlanWords, Case.Sensitive);
        prompt.ShouldContain("(No plan was recorded for this run.)", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_StepsReviewWithAChange_SendsTheDiffFromTheRunsStart()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Check(),
            StepBuilder.Land());

        // The scripted commits answer only for the commit the run started on, so a Review that diffed
        // from anywhere else would be handed an empty diff.
        var commits = Substitute.For<IStepCommits>();
        commits
            .DiffAsync(Directory, "base-commit", Arg.Any<CancellationToken>())
            .Returns("diff --git a/src/Reader.cs b/src/Reader.cs\n+two");

        var (prompt, _) = await new StepInstructions(commits, NullLogger<StepInstructions>.Instance)
            .PromptAsync(run, 3, Brief, Directory, StepAssignment.Of(run, 3), CancellationToken.None);

        prompt.ShouldContain("src/Reader.cs", Case.Sensitive);
        prompt.ShouldContain("+two", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_StepsEditAfterAWorkflowEdit_SendsTheEarlierEditsWords()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Edit(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var prompt = await new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Changed the reader once.")
            .PromptAsync(3);

        prompt.ShouldContain("Changed the reader once.", Case.Sensitive);
        prompt.ShouldNotContain(PlanWords, Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_StepsEditAfterAFix_SendsTheOrdinaryEditPromptWithTheFixesWords()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Edit().Named("Fix"),
            StepBuilder.Edit(),
            StepBuilder.Land());

        var prompt = await new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Changed the reader once.")
            .Sealed(3, ReviewWords)
            .Sealed(4, "Fixed the reader's buffer.")
            .PromptAsync(5);

        prompt.ShouldBe(AgentPrompts.Edit(Brief, "Fixed the reader's buffer."));
    }

    [Fact]
    public async Task PromptAsync_StepsPreviousStepHasNoCommit_SendsNoneOfAnOlderStepsWords()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Edit(),
            StepBuilder.Land());

        var prompt = await new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "The edit's own words, which must not reach past a lost commit.")
            .WithoutCommit(2)
            .PromptAsync(3);

        prompt.ShouldNotContain(PlanWords, Case.Sensitive);
        prompt.ShouldNotContain("The edit's own words", Case.Sensitive);
    }
}
