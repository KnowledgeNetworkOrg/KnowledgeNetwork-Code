using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

public sealed partial class LoopRulesTests
{
    [Fact]
    public void AddedReview_JourneyAfterASecondReview_TakesTheJourneyReviewsAgentAndModel()
    {
        var run = TwoReviewers();

        var added = LoopRules.AddedReview(run, 1, ReviewerRole.Journey, 2);

        added.Agent.ShouldBe("journey-agent");
        added.Model.ShouldBe("journey-model");
        added.Effort.ShouldBe("high");
        added.ReviewerRole.ShouldBe(ReviewerRole.Journey);
    }

    [Fact]
    public void AddedReview_Second_TakesTheRunsSecondReviewerPick()
    {
        var run = TwoReviewers();

        var added = LoopRules.AddedReview(run, 1, ReviewerRole.Second, 2);

        added.Agent.ShouldBe("picked-second");
        added.Model.ShouldBe("picked-model");
        added.Effort.ShouldBe("max");
        added.ReviewerRole.ShouldBe(ReviewerRole.Second);
    }

    [Fact]
    public void AddedReview_Second_TakesTheRunsSecondReviewerPoint()
    {
        var added = LoopRules.AddedReview(TwoReviewers(), 1, ReviewerRole.Second, 2);

        added.CompactAt.ShouldBe(600_000);
    }

    [Fact]
    public void AddedReview_Journey_TakesTheJourneyReviewsPoint()
    {
        var added = LoopRules.AddedReview(TwoReviewers(), 1, ReviewerRole.Journey, 2);

        added.CompactAt.ShouldBe(300_000);
    }

    [Fact]
    public void AddedReview_Always_CopiesTheNearestReviewsNamePerformerAndMaxFixes()
    {
        var run = TwoReviewers();

        foreach (var role in Enum.GetValues<ReviewerRole>())
        {
            var added = LoopRules.AddedReview(run, 1, role, 2);

            added.Name.ShouldBe("Review");
            added.Performer.ShouldBe(RunPerformer.Agent);
            added.MaxFixes.ShouldBe(6);
            added.Origin.ShouldBe(RunStepOrigin.ReviewLoop);
            added.BlockPart.ShouldBe(RunStepBlockPart.Reviews);
            added.Round.ShouldBe(2);
        }
    }

    [Fact]
    public void AddedReview_RunHasNoPicks_CopiesTheNearestReviewAsBefore()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1).ByAgent("journey-agent").UsingModel("journey-model"),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second)
                    .ByAgent("second-agent").UsingModel("second-model"))
            .Build();

        var added = LoopRules.AddedReview(run, 1, ReviewerRole.Journey, 2);

        (added.Agent, added.Model).ShouldBe(("second-agent", "second-model"));
    }

    [Fact]
    public void AddedReview_RunHasNoPicks_CopiesTheNearestReviewsPoint()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .ByAgent("journey-agent").UsingModel("journey-model"),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second)
                    .ByAgent("second-agent").UsingModel("second-model").CompactingAt(200_000))
            .Build();

        var added = LoopRules.AddedReview(run, 1, ReviewerRole.Journey, 2);

        added.CompactAt.ShouldBe(200_000);
    }

    [Fact]
    public void AddedReview_JourneyAfterAWorkflowReviewThatNamesItsAgent_KeepsThatAgent()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                    .ByAgent("workflow-agent").UsingModel("workflow-model"))
            .WithPicks(OurPicks())
            .Build();

        var added = LoopRules.AddedReview(run, 0, ReviewerRole.Journey, 1);

        (added.Agent, added.Model).ShouldBe(("workflow-agent", "workflow-model"));
    }

    [Fact]
    public void PartnerOf_AdjacentReviewsOfEachRole_FindEachOther()
    {
        var run = TwoReviewers();

        LoopRules.PartnerOf(run, 0).ShouldBe(1);
        LoopRules.PartnerOf(run, 1).ShouldBe(0);
    }

    [Fact]
    public void PartnerOf_OtherRoleBefore_FindsIt()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews).AsReviewer(ReviewerRole.Second),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews))
            .Build();

        LoopRules.PartnerOf(run, 1).ShouldBe(0);
    }

    [Fact]
    public void PartnerOf_FixBetweenThem_FindsNone()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews).AsReviewer(ReviewerRole.Second))
            .Build();

        LoopRules.PartnerOf(run, 0).ShouldBeNull();
        LoopRules.PartnerOf(run, 2).ShouldBeNull();
    }

    [Fact]
    public void PartnerOf_CheckBetweenThem_FindsNone()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews).AsReviewer(ReviewerRole.Second))
            .Build();

        LoopRules.PartnerOf(run, 0).ShouldBeNull();
        LoopRules.PartnerOf(run, 2).ShouldBeNull();
    }

    [Fact]
    public void PartnerOf_NeighboursOfItsOwnRole_FindsNone()
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews))
            .Build();

        LoopRules.PartnerOf(run, 0).ShouldBeNull();
        LoopRules.PartnerOf(run, 1).ShouldBeNull();
    }

    private static Run TwoReviewers() => RunBuilder.WithSteps(
            StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1).ByAgent("journey-agent").UsingModel("journey-model")
                .UsingEffort("high").CompactingAt(300_000).AllowingFixes(4),
            StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second)
                .ByAgent("second-agent").UsingModel("second-model").UsingEffort("max").AllowingFixes(6))
        .WithPicks(OurPicks())
        .Build();

    private static RunPicks OurPicks() => new()
    {
        Writer = new AgentPick
        {
            Agent = "writer-agent",
            Model = "writer-model",
            Effort = "low",
            CompactAt = 100_000,
        },
        Reviewer = new AgentPick
        {
            Agent = "picked-journey",
            Model = "picked-journey-model",
            Effort = "high",
            CompactAt = 400_000,
        },
        SecondReviewer = new AgentPick
        {
            Agent = "picked-second",
            Model = "picked-model",
            Effort = "max",
            CompactAt = 600_000,
        },
    };
}
