using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>What a Resolve and the Land loop's readers are handed about the sides of a merge and the run's earlier findings.</summary>
public sealed partial class StepInstructionsTests
{
    private const string UnreadableHistory = "(The history of the two sides could not be read.)";

    [Fact]
    public async Task PromptAsync_Resolve_IsHandedTheHistoryOfHeadAndMergeHeadOnItsConflictedFiles()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit().Named("Resolve").InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Land());

        var conflicted = new[] { "src/Reader.cs", "src/Writer.cs" };
        var scenario = new Scenario(run).History(HistoryFor());

        var prompt = await scenario.PromptAsync(2, conflicted: conflicted);

        var asked = scenario.HistoryAsked!.Value;
        asked.First.ShouldBe("HEAD");
        asked.Second.ShouldBe("MERGE_HEAD");
        asked.Paths.ShouldBe(conflicted);
        asked.Newest.ShouldBe(6);
        prompt.ShouldContain("<merge-history>", Case.Sensitive);
        prompt.ShouldContain("e41b0aa", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_ResolveWithEightCommitsTouching_AsksForSixAndSaysTwoMoreTouchedThem()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit().Named("Resolve").InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Land());

        var newest = Enumerable.Range(1, 6)
            .Select(at => new HistoryCommit($"abc123{at}", $"Change {at}", ["src/Reader.cs"]))
            .ToList();

        var scenario = new Scenario(run).History(
            new MergeHistory(
                new MergeSideHistory(8, 8, newest),
                new MergeSideHistory(0, 0, [])));

        var prompt = await scenario.PromptAsync(2, conflicted: ["src/Reader.cs"]);

        // The history below is scripted, so only this literal can redden when MergeHistoryWords.Newest changes.
        scenario.HistoryAsked!.Value.Newest.ShouldBe(6);
        prompt.ShouldContain("and 2 more touched these files", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_ResolveWithoutConflictedFiles_ReadsNoHistory()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit().Named("Resolve").InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Land());

        var scenario = new Scenario(run).History(HistoryFor());

        var prompt = await scenario.PromptAsync(2, conflicted: []);

        scenario.HistoryAsked.ShouldBeNull();
        prompt.ShouldNotContain("<merge-history>", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_Resolve_IsHandedTheEarlierFindings()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews)
                .InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Edit().Named("Resolve").InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Land());

        run = run.WithStep(2, step => step with { Findings = Reported("R1-1") });

        var prompt = await new Scenario(run)
            .History(HistoryFor())
            .PromptAsync(3, conflicted: ["src/Reader.cs"]);

        prompt.ShouldContain("<earlier-findings>", Case.Sensitive);
        prompt.ShouldContain("R1-1", Case.Sensitive);
        prompt.ShouldContain("so do not answer them", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_LandLoopReviewer_ShowsEachResolvesHistoryBetweenItsComparisonsAndItsDiff()
    {
        var run = LandReviewRun();
        run = run.WithStep(4, step => step with { ConflictedFiles = ["src/Reader.cs"] });
        var commit = $"commit-{run.Steps[4].Id}";

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, LandBlockWords)
            .Sealed(4, LandResolveWords)
            .Succeeded(4)
            .CommitChange("diff --git a/src/Reader.cs b/src/Reader.cs\n+the resolution")
            .MergeSides("", "diff --git a/src/Reader.cs b/src/Reader.cs\n-base\n+ours")
            .History(HistoryFor());

        var prompt = await scenario.PromptAsync(5);

        var asked = scenario.HistoryAsked!.Value;
        asked.First.ShouldBe($"{commit}^1");
        asked.Second.ShouldBe($"{commit}^2");
        asked.Paths.ShouldBe(["src/Reader.cs"]);
        asked.Newest.ShouldBe(6);
        prompt.IndexOf("<compared-with side=\"the base branch's side\">", StringComparison.Ordinal)
            .ShouldBeLessThan(prompt.IndexOf("<merge-history>", StringComparison.Ordinal));
        prompt.IndexOf("<merge-history>", StringComparison.Ordinal)
            .ShouldBeLessThan(prompt.IndexOf("<diff>", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PromptAsync_LandResolveWithoutRecordedFiles_ReadsNoHistory()
    {
        var scenario = new Scenario(LandReviewRun())
            .Sealed(1, PlanWords)
            .Sealed(3, LandBlockWords)
            .Sealed(4, LandResolveWords)
            .Succeeded(4)
            .CommitChange("")
            .History(HistoryFor());

        var prompt = await scenario.PromptAsync(5);

        scenario.HistoryAsked.ShouldBeNull();
        prompt.ShouldNotContain("<merge-history>", Case.Sensitive);
        prompt.ShouldContain("conflicted files were not recorded", Case.Insensitive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PromptAsync_HistoryUnreadable_SaysSoAndHandsOnTheRest(bool resolve)
    {
        string prompt;
        var logger = new RecordingLogger<StepInstructions>();

        if (resolve)
        {
            var run = Build(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit().Named("Resolve").InsertedBy(RunStepOrigin.LandLoop, 1),
                StepBuilder.Land());

            prompt = await new Scenario(run)
                .HistoryUnreadable()
                .PromptAsync(2, logger, ["src/Reader.cs"]);
        }
        else
        {
            var run = LandReviewRun();
            run = run.WithStep(4, step => step with { ConflictedFiles = ["src/Reader.cs"] });

            prompt = await new Scenario(run)
                .Sealed(1, PlanWords)
                .Sealed(3, LandBlockWords)
                .Sealed(4, LandResolveWords)
                .Succeeded(4)
                .CommitChange("")
                .MergeSides("", "")
                .HistoryUnreadable()
                .PromptAsync(5, logger);
        }

        prompt.ShouldContain(UnreadableHistory, Case.Sensitive);
        logger.Entries.ShouldContain(entry =>
            entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning
            && entry.Message.Contains("could not read the history"));
    }

    [Fact]
    public async Task PromptAsync_LandLoopReviewer_IsHandedTheEarlierFindings()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Edit().Named("Resolve").InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Land());

        run = run
            .WithStep(2, step => step with { Findings = Reported("R1-1") })
            .WithStep(4, step => step with { ConflictedFiles = ["src/Reader.cs"] });

        var prompt = await new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "one\n")
            .Sealed(3, LandBlockWords)
            .Sealed(4, LandResolveWords)
            .Succeeded(4)
            .CommitChange("diff --git a/src/Reader.cs b/src/Reader.cs\n+the resolution")
            .MergeSides("", "")
            .History(HistoryFor())
            .PromptAsync(5);

        var earlier = prompt[
            prompt.IndexOf("<earlier-findings>", StringComparison.Ordinal)
                ..prompt.IndexOf("</earlier-findings>", StringComparison.Ordinal)];

        earlier.ShouldContain("R1-1", Case.Sensitive);
        prompt.ShouldContain("they are history, not yours to answer", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_LandReviewFix_IsHandedTheEarlierFindings()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Review().InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Edit().Named("Fix").InStage(RunStage.Delivery).InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Land());

        run = run
            .WithStep(2, step => step with { Findings = Reported("R1-1") })
            .WithStep(4, step => step with { ForTheLandReview = true });

        var prompt = await new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, ReviewWords)
            .Sealed(3, LandBlockWords)
            .PromptAsync(4);

        prompt.ShouldContain("<earlier-findings>", Case.Sensitive);
        prompt.ShouldContain("R1-1", Case.Sensitive);
        prompt.ShouldContain("Do not undo a fix listed here", Case.Sensitive);
        prompt.ShouldNotContain("yours-to-answer", Case.Sensitive);
    }

    private static MergeHistory HistoryFor() =>
        new(
            new MergeSideHistory(
                9,
                2,
                [
                    new HistoryCommit("e41b0aa", "Edit #755", ["src/Reader.cs"]),
                    new HistoryCommit("a1b2c3d", "Second run commit", []),
                ]),
            new MergeSideHistory(
                14,
                1,
                [new HistoryCommit("3f2a1c9", "Under Exhaustive, ... (#753)", ["src/Reader.cs"])]));
}
