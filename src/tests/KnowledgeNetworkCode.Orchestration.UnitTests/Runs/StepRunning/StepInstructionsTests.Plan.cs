using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>What a Plan sends, what an Edit after it and a Resolve are handed, read from the files
/// the steps sealed rather than from git.</summary>
public sealed partial class StepInstructionsTests
{
    [Fact]
    public async Task PromptAsync_PlanStepRenamed_StillSendsThePlanPrompt()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan().Named("Think it over"),
            StepBuilder.Land());

        var prompt = await new Scenario(run).PromptAsync(1);

        prompt.ShouldBe(AgentPrompts.Plan(Brief));
    }

    [Fact]
    public async Task PromptAsync_EditAfterAPlan_SendsTheOrdinaryEditPromptWithThePlansWords()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Land());

        var prompt = await new Scenario(run).Sealed(1, PlanWords).PromptAsync(2);

        prompt.ShouldBe(AgentPrompts.Edit(Brief, PlanWords));
    }

    [Fact]
    public async Task PromptAsync_PlanRanWithAModel_ItsWordsAreStillFound()
    {
        // The file name carries the model the plan ran with, so a reader handed the run without that
        // fact computes a different name and finds nothing.
        var run = Build(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .WithStep(1, step => step with
            {
                RanWith = new StepRanWith { Program = "claude-code test", Model = "claude-sonnet-5" },
            });

        var prompt = await new Scenario(run).Sealed(1, PlanWords).PromptAsync(2);

        prompt.ShouldBe(AgentPrompts.Edit(Brief, PlanWords));
    }

    [Fact]
    public async Task PromptAsync_StepInsertedInFrontOfThePlan_StillSendsThePlansWords()
    {
        // The plan keeps its identity while two steps are put in front of it, so the Edit finds it
        // by that identity rather than by the position it now holds (#374).
        var run = Build(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .InsertingAfter(
                0,
                RunStage.Plan,
                [
                    StepBuilder.Edit().Named("In front").Build(),
                    StepBuilder.Edit().Named("Also in front").Build(),
                ]);

        var prompt = await new Scenario(run).Sealed(3, PlanWords).PromptAsync(4);

        prompt.ShouldBe(AgentPrompts.Edit(Brief, PlanWords));
    }

    [Fact]
    public async Task PromptAsync_ResolveWithConflictedFiles_SendsTheResolvePromptWithTheList()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit().InsertedBy(RunStepOrigin.LandLoop, 1),
            StepBuilder.Land());

        var conflicted = new[] { "README.md", "src/Reader.cs" };

        var commits = Substitute.For<IStepCommits>();
        commits
            .MergeHistoryAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(MergeHistory.Nothing));

        var (prompt, _) = await new StepInstructions(
                commits,
                NullLogger<StepInstructions>.Instance)
            .PromptAsync(
                run,
                2,
                Brief,
                Directory,
                StepAssignment.Of(run, 2),
                CancellationToken.None,
                conflicted);

        prompt.ShouldBe(AgentPrompts.Resolve(Brief, conflicted));
        prompt.ShouldContain("resolve every conflict", Case.Sensitive);
    }
}
