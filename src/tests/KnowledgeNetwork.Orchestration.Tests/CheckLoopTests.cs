using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The Check loop's one rule, decided off the Check's own round in the loop rather than by counting
/// Check-then-Edit pairs backwards (<c>ADR-008</c> §3).
/// </summary>
public sealed class CheckLoopTests
{
    [Fact]
    public void GoesRound_WorkflowCheckFails_GoesRound()
    {
        // The workflow's own Check is round 0, so it has the whole bound ahead of it.
        var run = Checks((RunStepOrigin.Workflow, null));

        Assert.True(CheckLoop.GoesRound(run, 0, CheckVerdict.Fail));
    }

    [Fact]
    public void GoesRound_CheckLoopCheckBelowItsBound_GoesRound()
    {
        var run = Checks((RunStepOrigin.CheckLoop, CheckLoop.MaxFixes - 1));

        Assert.True(CheckLoop.GoesRound(run, 0, CheckVerdict.Fail));
    }

    [Fact]
    public void GoesRound_CheckLoopCheckAtItsBound_DoesNotGoRound()
    {
        // Round 3 is the fourth Check: three Fixes have answered, so its FAIL fails the run.
        var run = Checks((RunStepOrigin.CheckLoop, CheckLoop.MaxFixes));

        Assert.False(CheckLoop.GoesRound(run, 0, CheckVerdict.Fail));
    }

    [Fact]
    public void GoesRound_CheckPasses_DoesNotGoRound()
    {
        var run = Checks((RunStepOrigin.Workflow, null));

        Assert.False(CheckLoop.GoesRound(run, 0, CheckVerdict.Pass));
    }

    [Fact]
    public void GoesRound_CheckSaidNothing_DoesNotGoRound()
    {
        // A check that did not say PASS or FAIL fails the run rather than being run again.
        var run = Checks((RunStepOrigin.Workflow, null));

        Assert.False(CheckLoop.GoesRound(run, 0, null));
    }

    [Fact]
    public void GoesRound_StepIsNotACheck_DoesNotGoRound()
    {
        var run = Checks((RunStepOrigin.Workflow, null)) with
        {
            Steps =
            [
                new RunStep { Name = "Edit", Kind = RunStepKind.Edit, Performer = RunPerformer.Agent },
            ],
        };

        Assert.False(CheckLoop.GoesRound(run, 0, CheckVerdict.Fail));
    }

    [Fact]
    public void GoesRound_CheckAddedByTheReviewLoop_ReadsItAsRoundZero()
    {
        // A loop reads only its own rounds: a round the review loop gave a step means nothing here.
        var run = Checks((RunStepOrigin.ReviewLoop, 9));

        Assert.True(CheckLoop.GoesRound(run, 0, CheckVerdict.Fail));
    }

    private static Run Checks(params (RunStepOrigin Origin, int? Round)[] checks) => new()
    {
        Id = "aaaaaaaa",
        Repository = "someone/some-repo",
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = [.. checks.Select(check => new RunStep
        {
            Name = "Check",
            Kind = RunStepKind.Check,
            Performer = RunPerformer.Agent,
            Origin = check.Origin,
            Round = check.Round,
        })],
    };
}
