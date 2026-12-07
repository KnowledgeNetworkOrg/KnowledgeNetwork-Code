using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

/// <summary>
/// The list of steps a run is made from, and the stage each step is given.
/// </summary>
public sealed class WorkflowTests
{
    [Fact]
    public void Default_Always_NamesAndPerformersFollowKind()
    {
        Workflow.Default.Steps.Select(step => step.Name).ShouldBe(["Prepare", "Plan", "Edit", "Check", "Review", "Land"]);

        foreach (var step in Workflow.Default.Steps)
        {
            step.Name.ShouldBe(step.Kind.ToString());
            step.Performer.ShouldBe(Workflow.PerformerOf(step.Kind));
        }

        Workflow.PerformerOf(RunStepKind.Review).ShouldBe(RunPerformer.Agent);
        Workflow.PerformerOf(RunStepKind.Approve).ShouldBe(RunPerformer.Person);
    }

    [Fact]
    public void Default_Always_HoldsTheReviewBlockAfterTheEdit()
    {
        // The Check and the Review are one sealed block, the tests first (ADR-013 §1).
        Workflow.Default.Steps.Select(step => step.Kind).ShouldBe(
            [RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Review, RunStepKind.Land]);
        Workflow.Default.Steps.Single(step => step.Kind == RunStepKind.Review).MaxFixes.ShouldBe(Workflow.DefaultMaxFixes);
    }

    [Fact]
    public void PerformerOf_Approve_ReturnsPerson()
    {
        // The gate: a run stops at an approve step and waits until a person answers, and the
        // machine never answers its own gate. The word arrived with the approval kind (#145).
        Workflow.PerformerOf(RunStepKind.Approve).ShouldBe(RunPerformer.Person);
    }

    [Fact]
    public void NewSteps_Always_NumbersStepsFromOneInListOrder()
    {
        // A run's steps take their identities here when it copies its workflow (#373).
        Workflow.Default.NewSteps().Select(step => step.Id).ShouldBe([1, 2, 3, 4, 5, 6]);
    }

    [Fact]
    public void NewSteps_DefaultList_GivesDefaultStages()
    {
        Workflow.Default.NewSteps().Select(step => step.Stage).ShouldBe([RunStage.Plan, RunStage.Plan, RunStage.Implementation, RunStage.Review, RunStage.Review, RunStage.Delivery]);
    }

    [Fact]
    public void NewSteps_StepNamesAgentAndModel_KeepsThem()
    {
        var steps = Workflow.NewSteps(
        [
            new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
            new()
            {
                Kind = RunStepKind.Plan,
                Name = "Plan",
                Performer = RunPerformer.Agent,
                Agent = "opencode",
                Model = "opencode/deepseek-v4-flash-vision-exp",
            },
            new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
        ]);

        steps[1].Agent.ShouldBe("opencode");
        steps[1].Model.ShouldBe("opencode/deepseek-v4-flash-vision-exp");
        steps[0].Agent.ShouldBeNull();
    }

    [Fact]
    public void NewSteps_StepAgentHasSurroundingWhitespace_TrimsIt()
    {
        // StartAsync validates the trimmed name, so the run must store the trimmed one; otherwise a
        // padded name passes start-up and is then refused by a lookup that never trims.
        var steps = Workflow.NewSteps(
        [
            new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
            new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Agent = "  opencode  ", Model = " opus " },
            new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
        ]);

        steps[1].Agent.ShouldBe("opencode");
        steps[1].Model.ShouldBe("opus");
    }

    [Fact]
    public void NewSteps_StepAgentIsBlank_LeavesItNull()
    {
        var steps = Workflow.NewSteps(
        [
            new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
            new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent, Agent = "   " },
            new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
        ]);

        steps[1].Agent.ShouldBeNull();
    }

    [Fact]
    public void NewSteps_ReviewRound_KeepsEditAndCheckInReviewStage()
    {
        var steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Review,
            RunStepKind.Edit,
            RunStepKind.Check,
            RunStepKind.Review,
            RunStepKind.Edit,
            RunStepKind.Check,
            RunStepKind.Land));

        steps.Select(step => step.Stage).ShouldBe([
            RunStage.Plan,
            RunStage.Plan,
            RunStage.PlanReview,
            RunStage.Implementation,
            RunStage.Review,
            RunStage.Review,
            RunStage.Review,
            RunStage.Review,
            RunStage.Delivery,
        ]);
    }

    [Fact]
    public void NewSteps_CheckDirectlyBeforeAReviewAfterAnEdit_GivesTheBlockItsParts()
    {
        var steps = Workflow.Default.NewSteps();

        steps.Select(step => step.BlockPart).ShouldBe(
            [null, null, null, RunStepBlockPart.Tests, RunStepBlockPart.Reviews, null]);
        steps.Select(step => step.Stage).ShouldBe(
            [RunStage.Plan, RunStage.Plan, RunStage.Implementation, RunStage.Review, RunStage.Review, RunStage.Delivery]);
    }

    [Fact]
    public void NewSteps_ReviewBeforeTheCheck_GivesNoStepAPart()
    {
        // A list in the order before the block is not one: no step of it is read as in a block.
        var steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review, RunStepKind.Check, RunStepKind.Land));

        steps.ShouldAllBe(step => step.BlockPart == null);
    }

    [Fact]
    public void NewSteps_CheckAndReviewBeforeAnyEdit_GivesNoStepAPart()
    {
        // A Review before any Edit reviews the plan and is no part of the block.
        var steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Check, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Land));

        steps.ShouldAllBe(step => step.BlockPart == null);
    }

    [Fact]
    public void WithReviewBlock_DefaultList_ComesBackUnchanged()
    {
        Workflow.WithReviewBlock(Workflow.Default.Steps).ShouldBe(Workflow.Default.Steps);
    }

    [Fact]
    public void WithReviewBlock_ReviewThenCheckList_PutsTheBlockInTheReviewsPlace()
    {
        var steps = Workflow.WithReviewBlock(Before(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review, RunStepKind.Check, RunStepKind.Land));

        steps.Select(step => step.Kind).ShouldBe(
            [RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Review, RunStepKind.Land]);
    }

    [Fact]
    public void WithReviewBlock_ListWithOnlyAReview_GainsACheckBeforeIt()
    {
        var steps = Workflow.WithReviewBlock(Before(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review, RunStepKind.Land));

        steps.Select(step => step.Kind).ShouldBe(
            [RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Review, RunStepKind.Land]);
    }

    [Fact]
    public void WithReviewBlock_ListWithOnlyACheck_GainsAReviewAfterIt()
    {
        var steps = Workflow.WithReviewBlock(Before(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land));

        steps.Select(step => step.Kind).ShouldBe(
            [RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Review, RunStepKind.Land]);
        steps[4].MaxFixes.ShouldBe(Workflow.DefaultMaxFixes);
    }

    [Fact]
    public void WithReviewBlock_TwoReviewsAndACheck_BecomeOneBlock()
    {
        var steps = Workflow.WithReviewBlock(Before(
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review, RunStepKind.Review, RunStepKind.Check, RunStepKind.Land));

        steps.Select(step => step.Kind).ShouldBe(
            [RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Review, RunStepKind.Land]);
    }

    [Fact]
    public void WithReviewBlock_ReviewBeforeAnyEdit_StaysOutsideTheBlock()
    {
        var steps = Workflow.WithReviewBlock(Before(
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land));

        steps.Select(step => step.Kind).ShouldBe(
            [RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Review, RunStepKind.Land]);
    }

    [Fact]
    public void WithReviewBlock_CheckBeforeAnyEdit_MovesIntoTheBlock()
    {
        var steps = Workflow.WithReviewBlock(Before(
            RunStepKind.Prepare, RunStepKind.Check, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Land));

        steps.Select(step => step.Kind).ShouldBe(
            [RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Review, RunStepKind.Land]);
    }

    [Fact]
    public void WithReviewBlock_CheckBetweenTwoEdits_PutsTheBlockAfterTheSecondEdit()
    {
        var steps = Workflow.WithReviewBlock(Before(
            RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Edit, RunStepKind.Review, RunStepKind.Land));

        steps.Select(step => step.Kind).ShouldBe(
            [RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Review, RunStepKind.Land]);
    }

    [Fact]
    public void WithReviewBlock_ReviewWithoutMaxFixes_GetsTheDefault()
    {
        // A Review with none starts no loop, so a block built from one would never go round.
        var steps = Workflow.WithReviewBlock(Before(
            RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review, RunStepKind.Land));

        steps.Single(step => step.Kind == RunStepKind.Review).MaxFixes.ShouldBe(Workflow.DefaultMaxFixes);
    }

    [Fact]
    public void WithReviewBlock_ReviewWithMaxFixes_KeepsIt()
    {
        var list = Before(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review, RunStepKind.Land)
            .Select(step => step.Kind == RunStepKind.Review ? step with { MaxFixes = 2 } : step)
            .ToList();

        Workflow.WithReviewBlock(list).Single(step => step.Kind == RunStepKind.Review).MaxFixes.ShouldBe(2);
    }

    [Fact]
    public void WithReviewBlock_BlockStepsNameAnAgentModelAndEffort_KeepTheFirstOfEachKind()
    {
        var list = Before(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Review, RunStepKind.Check, RunStepKind.Check, RunStepKind.Land)
            .Select((step, index) => index switch
            {
                3 => step with { Name = "Look", Agent = "opencode", Model = "m1", Effort = "high", Stage = RunStage.Review },
                4 => step with { Name = "Build", Agent = "claude", Model = "m2", Effort = "low" },
                5 => step with { Name = "Build again", Agent = "other" },
                _ => step,
            })
            .ToList();

        var steps = Workflow.WithReviewBlock(list);

        steps[3].ShouldBe(new WorkflowStep
        {
            Kind = RunStepKind.Check,
            Name = "Build",
            Performer = RunPerformer.Agent,
            Agent = "claude",
            Model = "m2",
            Effort = "low",
        });
        steps[4].Name.ShouldBe("Look");
        steps[4].Agent.ShouldBe("opencode");
        steps[4].Model.ShouldBe("m1");
        steps[4].Effort.ShouldBe("high");
        steps[4].Stage.ShouldBeNull();
    }

    [Fact]
    public void WithReviewBlock_ListWithNoEdit_ComesBackUnchanged()
    {
        // Its Reviews are plan reviews, and a Check there has no change to test: the start check refuses it.
        var list = Before(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Check, RunStepKind.Land);

        var once = Workflow.WithReviewBlock(list);

        once.ShouldBe(list);
        Workflow.WithReviewBlock(once).ShouldBe(list);
    }

    [Fact]
    public void WithReviewBlock_ListWithNeitherAfterAnEdit_ComesBackUnchanged()
    {
        var list = Before(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Land);

        Workflow.WithReviewBlock(list).ShouldBe(list);
    }

    [Fact]
    public void WithReviewBlock_AppliedTwice_ChangesNothingTheSecondTime()
    {
        var once = Workflow.WithReviewBlock(Before(
            RunStepKind.Prepare, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Review, RunStepKind.Check, RunStepKind.Land));

        Workflow.WithReviewBlock(once).ShouldBe(once);
    }

    private static IReadOnlyList<WorkflowStep> Before(params RunStepKind[] kinds) =>
        WorkflowStepsBuilder.OfKinds(kinds);

    [Fact]
    public void NewSteps_GivenStageNotEarlier_KeepsIt()
    {
        var kinds = WorkflowStepsBuilder.OfKinds(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land);

        var withGivenStage = kinds
            .Select((step, index) => index == 2 ? step with { Stage = RunStage.Review } : step)
            .ToList();

        var steps = Workflow.NewSteps(withGivenStage);

        steps[2].Stage.ShouldBe(RunStage.Review);

        // The step after an explicitly given stage still takes it as "the step before", so Check
        // is carried along to Review rather than dropping back to Implementation.
        steps[3].Stage.ShouldBe(RunStage.Review);
    }
}
