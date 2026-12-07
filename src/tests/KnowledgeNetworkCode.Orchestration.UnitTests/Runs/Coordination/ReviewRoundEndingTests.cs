using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

/// <summary>How a paired reviewer's ending is written onto the run (ADR-013 §5).</summary>
public sealed class ReviewRoundEndingTests
{
    [Fact]
    public async Task SealAsync_SealsInListOrder_AndTheSecondSeesTheFirstsEnding()
    {
        var run = RunBuilder.WithSteps(StepBuilder.Review(), StepBuilder.Review()).Build();
        var steps = new SealingSteps();

        var results = await new ReviewRoundEnding(steps).SealAsync(
            run,
            [
                (1, new ReviewRead(Draft(run, 1), null)),
                (0, new ReviewRead(Draft(run, 0), null)),
            ],
            new TaskBrief { Repository = "someone/some-repo", Title = "The agent steps" },
            CancellationToken.None);

        steps.Sealed.ShouldBe([0, 1]);
        steps.FirstStateSeenForSecond.ShouldBe(RunStepState.Succeeded);
        results[0].Commit.ShouldBe("commit-0");
        results[1].Commit.ShouldBe("commit-1");
    }

    private static ReviewDraft Draft(Run run, int position) => new()
    {
        Run = run,
        Position = position,
        Step = run.Steps[position],
        Assignment = null!,
        Directory = "",
        StepBase = "",
        Description = "",
        RanWith = null!,
        Watched = null!,
        Judged = null!,
        WordsFile = "",
    };

    private sealed class SealingSteps : IAgentStepRunner
    {
        public List<int> Sealed { get; } = [];

        public RunStepState? FirstStateSeenForSecond { get; private set; }

        public Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default) =>
            Task.FromResult(new AgentStepResult { Succeeded = true, Detail = "Reviewed." });

        public Task<AgentStepResult> SealReviewAsync(
            ReviewDraft draft,
            Run recordRun,
            TaskBrief brief,
            CancellationToken stoppingToken = default)
        {
            if (draft.Position == 1)
            {
                FirstStateSeenForSecond = recordRun.Steps[0].State;
            }

            Sealed.Add(draft.Position);

            return Task.FromResult(new AgentStepResult
            {
                Succeeded = true,
                Detail = "Reviewed.",
                Commit = $"commit-{draft.Position}",
            });
        }

        public Task<string?> RecordCancelAsync(
            Run run,
            int position,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }
    [Fact]
    public void Recorded_ASealedReviewer_KeepsItsSentence()
    {
        var run = RunBuilder.WithSteps(StepBuilder.Review()).Build();

        var recorded = ReviewRoundEnding.Recorded(run, 0, new AgentStepResult
        {
            Succeeded = true,
            Detail = "Reviewed the change: PASS.",
        });

        recorded.Steps[0].State.ShouldBe(RunStepState.Succeeded);
        recorded.Steps[0].Detail.ShouldBe("Reviewed the change: PASS.");
    }

    [Fact]
    public void Recorded_ASilentReviewer_IsInterruptedAsItsMoveSays()
    {
        // The silence watch ends a reviewer with Interrupt, so its recorded ending has to be the
        // same state the pair's move writes (STEP_MOVES_SPEC.md C5).
        var run = RunBuilder.WithSteps(StepBuilder.Review()).Build();

        var recorded = ReviewRoundEnding.Recorded(run, 0, new AgentStepResult
        {
            Succeeded = false,
            Detail = "No word from the agent for 2 minutes, so this step was stopped.",
            Outcome = AgentOutcome.Failed,
            EndingState = RunStepState.Interrupted,
        });

        recorded.Steps[0].State.ShouldBe(RunStepState.Interrupted);
    }

    [Fact]
    public void Recorded_AnAttemptThatLeftNoFiles_ClearsTheEarlierAttempts()
    {
        var run = RunBuilder.WithSteps(StepBuilder.Review()).Build()
            .WithStep(0, step => step with { FilesCommittedApart = ["notes.md"] });

        var recorded = ReviewRoundEnding.Recorded(run, 0, new AgentStepResult
        {
            Succeeded = true,
            Detail = "Reviewed the change: PASS.",
        });

        recorded.Steps[0].FilesCommittedApart.ShouldBeEmpty();
    }
}
