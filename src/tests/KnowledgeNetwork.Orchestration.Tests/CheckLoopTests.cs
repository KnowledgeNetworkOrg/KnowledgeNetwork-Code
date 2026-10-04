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
    public void GoesRound_CheckAfterAPause_CountsFromThePause()
    {
        // The bound counts from the loop's last pause: a Check of round 4 after a pause of round 3
        // has only one round since that pause, so it goes round rather than pausing.
        var run = CheckAfterAPause(CheckLoop.MaxFixes, CheckLoop.MaxFixes + 1);

        Assert.True(CheckLoop.GoesRound(run, 1, CheckVerdict.Fail));
    }

    [Fact]
    public void GoesRound_CheckLoopCheckAtItsBound_DoesNotGoRound()
    {
        // Round 3 is the fourth Check: three Fixes have answered, so its FAIL pauses rather than
        // going round.
        var run = Checks((RunStepOrigin.CheckLoop, CheckLoop.MaxFixes));

        Assert.False(CheckLoop.GoesRound(run, 0, CheckVerdict.Fail));
    }

    [Fact]
    public void Pauses_CheckLoopCheckAtItsBound_Pauses()
    {
        var run = Checks((RunStepOrigin.CheckLoop, CheckLoop.MaxFixes));

        Assert.True(CheckLoop.Pauses(run, 0, CheckVerdict.Fail));
    }

    [Fact]
    public void Pauses_CheckBelowItsBound_DoesNotPause()
    {
        var run = Checks((RunStepOrigin.CheckLoop, CheckLoop.MaxFixes - 1));

        Assert.False(CheckLoop.Pauses(run, 0, CheckVerdict.Fail));
    }

    [Fact]
    public void Pauses_CheckSaidNothing_DoesNotPause()
    {
        // Only a FAIL pauses; a check that said neither PASS nor FAIL fails the run instead.
        var run = Checks((RunStepOrigin.Workflow, null));

        Assert.False(CheckLoop.Pauses(run, 0, null));
    }

    [Fact]
    public void Pauses_CheckSaysBlocked_PausesAtRoundZero()
    {
        // Nothing outside the change can be fixed, so a blocked Check pauses at once, whatever its
        // round and however many fixes its loop had left.
        var run = Checks((RunStepOrigin.Workflow, null));

        Assert.True(CheckLoop.Pauses(run, 0, CheckVerdict.Blocked));
    }

    [Fact]
    public void Pauses_CheckSaysBlockedAfterAFix_Pauses()
    {
        // A block after a Fix has run pauses as well: rounds left over do not send it round.
        var run = Checks((RunStepOrigin.CheckLoop, 1));

        Assert.True(CheckLoop.Pauses(run, 0, CheckVerdict.Blocked));
        Assert.False(CheckLoop.GoesRound(run, 0, CheckVerdict.Blocked));
    }

    [Fact]
    public void GoesRound_CheckSaysBlocked_DoesNotGoRound()
    {
        var run = Checks((RunStepOrigin.Workflow, null));

        Assert.False(CheckLoop.GoesRound(run, 0, CheckVerdict.Blocked));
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

    /// <summary>A check-loop Decide of one round, then a check-loop Check of a later round.</summary>
    private static Run CheckAfterAPause(int pauseRound, int checkRound) => new()
    {
        Id = "aaaaaaaa",
        Repository = "someone/some-repo",
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Steps =
        [
            new RunStep
            {
                Name = "Decide",
                Kind = RunStepKind.Approve,
                Performer = RunPerformer.Person,
                Origin = RunStepOrigin.CheckLoop,
                Round = pauseRound,
            },
            new RunStep
            {
                Name = "Check",
                Kind = RunStepKind.Check,
                Performer = RunPerformer.Agent,
                Origin = RunStepOrigin.CheckLoop,
                Round = checkRound,
            },
        ],
    };
}
