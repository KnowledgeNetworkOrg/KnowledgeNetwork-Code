using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>What the Land loop's reviewers are handed (ADR-013 §10).</summary>
public sealed partial class StepInstructionsTests
{
    private const string LandBlockWords = "The block's last review.";
    private const string LandResolveWords = "1. Kept both sides.";
    private const string LandJourneyWords = "The Land journey reviewer's words.";
    private const string LandSecondWords = "The Land second reviewer's words.";
    private const string LandFixWords = "Made the check pass.";

    [Fact]
    public async Task PromptAsync_LandLoopJourneyReviewer_IsHandedTheResolvesAndFixesWordsTheirChangeAndNoThread()
    {
        var run = LandReviewRun();

        run = run.WithStep(4, step => step with { ConflictedFiles = ["src/Reader.cs"] });

        var prompt = await new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, LandBlockWords)
            .Sealed(4, LandResolveWords)
            .Succeeded(4)
            .CommitChange("diff --git a/src/Reader.cs b/src/Reader.cs\n+the resolution")
            .MergeSides(
                "diff --git a/src/Reader.cs b/src/Reader.cs\n-run-old\n+the resolution",
                "diff --git a/src/Reader.cs b/src/Reader.cs\n-base-old\n+the resolution")
            .PromptAsync(5);

        prompt.ShouldContain(LandResolveWords, Case.Sensitive);
        prompt.ShouldContain("<step name=\"Resolve\"", Case.Sensitive);
        prompt.ShouldContain("+the resolution", Case.Sensitive);
        prompt.ShouldContain("what the Land loop changed after the reviews signed off", Case.Insensitive);
        prompt.ShouldContain("<compared-with side=\"this run's side\">", Case.Sensitive);
        prompt.ShouldContain("<compared-with side=\"the base branch's side\">", Case.Sensitive);
        prompt.IndexOf("<compared-with side=\"the base branch's side\">", StringComparison.Ordinal)
            .ShouldBeLessThan(prompt.IndexOf("<diff>", StringComparison.Ordinal));
        prompt.ShouldNotContain("<review-thread>", Case.Sensitive);
        prompt.ShouldNotContain(LandBlockWords, Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_ResolveThatKeptOneSide_ShowsTheDroppedSideAndNoCleanMerge()
    {
        // Git's combined diff is empty when a resolution keeps one side whole, which is the case a
        // reviewer most needs to see. The two side comparisons are what makes it visible.
        var run = LandReviewRun();

        run = run.WithStep(4, step => step with { ConflictedFiles = ["src/Reader.cs"] });

        var prompt = await new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, LandBlockWords)
            .Sealed(4, LandResolveWords)
            .Succeeded(4)
            .CommitChange("")
            .MergeSides(
                "",
                "diff --git a/src/Reader.cs b/src/Reader.cs\n-base\n+ours")
            .PromptAsync(5);

        prompt.ShouldContain("<compared-with side=\"this run's side\">", Case.Sensitive);
        prompt.ShouldContain("<compared-with side=\"the base branch's side\">", Case.Sensitive);
        prompt.ShouldContain("exactly this side's version", Case.Insensitive);
        prompt.ShouldContain("-base", Case.Sensitive);
        prompt.ShouldContain("+ours", Case.Sensitive);
        prompt.ShouldContain("or the merge went in cleanly", Case.Insensitive);
        prompt.ShouldNotContain("changed nothing", Case.Insensitive);
    }

    [Fact]
    public async Task PromptAsync_ResolveWithoutRecordedFiles_SaysTheSidesAreUnknown()
    {
        var run = LandReviewRun();

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, LandBlockWords)
            .Sealed(4, LandResolveWords)
            .Succeeded(4)
            .CommitChange("");

        var prompt = await scenario.PromptAsync(5);

        scenario.SidesAsked.ShouldBeFalse();
        prompt.ShouldNotContain("went in cleanly", Case.Insensitive);
        prompt.ShouldContain("conflicted files were not recorded", Case.Insensitive);
    }

    [Fact]
    public async Task PromptAsync_LandLoopReviewer_HandsOnlyTheSuccessfulLandLoopEditsOldestFirst()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit().Named("Outside"),
            StepBuilder.Edit().Named("Resolve").InStage(RunStage.Delivery)
                .InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Edit().Named("Fix").InStage(RunStage.Delivery)
                .InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Edit().Named("Fix").InStage(RunStage.Delivery)
                .InsertedBy(RunStepOrigin.LandLoop, 2),
            StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 2),
            StepBuilder.Land());

        run = run.WithStep(5, step => step with { State = RunStepState.Failed });

        var prompt = await new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "An Edit outside the Land loop.")
            .Sealed(3, LandResolveWords)
            .Sealed(4, LandFixWords)
            .Sealed(5, "The failed Fix's words.")
            .Succeeded(2)
            .Succeeded(3)
            .Succeeded(4)
            .CommitChange("diff --git a/src/Reader.cs b/src/Reader.cs\n+the change")
            .PromptAsync(6);

        prompt.ShouldContain(LandResolveWords, Case.Sensitive);
        prompt.ShouldContain(LandFixWords, Case.Sensitive);
        prompt.ShouldContain("<step name=\"Resolve\"", Case.Sensitive);
        prompt.ShouldContain("<step name=\"Fix\"", Case.Sensitive);
        prompt.ShouldNotContain("An Edit outside the Land loop.", Case.Sensitive);
        prompt.ShouldNotContain("The failed Fix's words.", Case.Sensitive);
        prompt.IndexOf("<step name=\"Resolve\"", StringComparison.Ordinal)
            .ShouldBeLessThan(prompt.IndexOf("<step name=\"Fix\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PromptAsync_LandResolveAndFix_LabelsEachByItsName()
    {
        // Both are Edits of the Land loop. A Resolve labelled "Fix" would hide which step merged.
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Edit().Named("Resolve").InStage(RunStage.Delivery)
                .InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Edit().Named("Fix").InStage(RunStage.Delivery)
                .InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1)
                .AsReviewer(ReviewerRole.Second),
            StepBuilder.Land());

        run = run.WithStep(5, step => step with { ForACheck = true });

        var prompt = await new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, LandBlockWords)
            .Sealed(4, LandResolveWords)
            .Sealed(5, LandFixWords)
            .Succeeded(4)
            .Succeeded(5)
            .CommitChange("diff --git a/src/Reader.cs b/src/Reader.cs\n+the change")
            .PromptAsync(6);

        prompt.ShouldContain("<entry step=\"Resolve, round 1\">", Case.Sensitive);
        prompt.ShouldContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
        prompt.ShouldContain(LandResolveWords, Case.Sensitive);
        prompt.ShouldContain(LandFixWords, Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_LandLoopSecondReviewer_IsHandedNoThreadAndNotItsPartnersWords()
    {
        var run = LandReviewRun();

        var prompt = await new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, LandBlockWords)
            .Sealed(4, LandResolveWords)
            .Succeeded(4)
            .Sealed(5, LandJourneyWords)
            .Succeeded(5)
            .CommitChange("diff --git a/src/Reader.cs b/src/Reader.cs\n+the resolution")
            .PromptAsync(6);

        prompt.ShouldContain(LandResolveWords, Case.Sensitive);
        prompt.ShouldNotContain("<review-thread>", Case.Sensitive);
        prompt.ShouldNotContain(LandJourneyWords, Case.Sensitive);
        prompt.ShouldNotContain(LandBlockWords, Case.Sensitive);
    }

    /// <summary>The run a Land review walks: the block, then a Resolve and the two reviewers.</summary>
    private static Run LandReviewRun() =>
        Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Edit().Named("Resolve").InStage(RunStage.Delivery)
                .InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1)
                .AsReviewer(ReviewerRole.Second),
            StepBuilder.Land());
}
