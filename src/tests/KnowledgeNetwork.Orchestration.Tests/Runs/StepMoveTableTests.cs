using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>
/// The table of moves, walked whole: every state against every event, on each kind of step that
/// the table treats apart (<c>docs/STEP_MOVES_SPEC.md</c> §2 and §8).
/// </summary>
public sealed class StepMoveTableTests
{
    [Fact]
    public void To_EveryStateAndEventOnAnAgentsStep_AllowsExactlyTheTable()
    {
        // Written out again here rather than read from the code, so the table and this list have to
        // agree row for row. Only a person answers, and only a Check asks for a fix.
        AssertExactly(AgentStep(), new Dictionary<(RunStepState, StepEvent), RunStepState>
        {
            [(RunStepState.Waiting, StepEvent.Start)] = RunStepState.Running,
            [(RunStepState.Waiting, StepEvent.Cancel)] = RunStepState.Cancelled,
            [(RunStepState.Waiting, StepEvent.Fail)] = RunStepState.Failed,
            [(RunStepState.Waiting, StepEvent.Interrupt)] = RunStepState.Interrupted,
            [(RunStepState.Running, StepEvent.Finish)] = RunStepState.Succeeded,
            [(RunStepState.Running, StepEvent.Fail)] = RunStepState.Failed,
            [(RunStepState.Running, StepEvent.Interrupt)] = RunStepState.Interrupted,
            [(RunStepState.Running, StepEvent.RunOutOfAllowance)] = RunStepState.Interrupted,
            [(RunStepState.Running, StepEvent.Cancel)] = RunStepState.Cancelled,
            [(RunStepState.Failed, StepEvent.Retry)] = RunStepState.Running,
            [(RunStepState.Interrupted, StepEvent.Retry)] = RunStepState.Running,
            [(RunStepState.Cancelled, StepEvent.Retry)] = RunStepState.Running,
        });
    }

    [Fact]
    public void To_EveryStateAndEventOnACheckStep_AllowsExactlyTheTable()
    {
        // An agent's step like any other, and the one that may ask for a fix when it says FAIL.
        AssertExactly(CheckStep(), new Dictionary<(RunStepState, StepEvent), RunStepState>
        {
            [(RunStepState.Waiting, StepEvent.Start)] = RunStepState.Running,
            [(RunStepState.Waiting, StepEvent.Cancel)] = RunStepState.Cancelled,
            [(RunStepState.Waiting, StepEvent.Fail)] = RunStepState.Failed,
            [(RunStepState.Waiting, StepEvent.Interrupt)] = RunStepState.Interrupted,
            [(RunStepState.Running, StepEvent.Finish)] = RunStepState.Succeeded,
            [(RunStepState.Running, StepEvent.RequestFix)] = RunStepState.FixRequested,
            [(RunStepState.Running, StepEvent.Fail)] = RunStepState.Failed,
            [(RunStepState.Running, StepEvent.Interrupt)] = RunStepState.Interrupted,
            [(RunStepState.Running, StepEvent.RunOutOfAllowance)] = RunStepState.Interrupted,
            [(RunStepState.Running, StepEvent.Cancel)] = RunStepState.Cancelled,
            [(RunStepState.Failed, StepEvent.Retry)] = RunStepState.Running,
            [(RunStepState.Interrupted, StepEvent.Retry)] = RunStepState.Running,
            [(RunStepState.Cancelled, StepEvent.Retry)] = RunStepState.Running,
        });
    }

    [Fact]
    public void To_EveryStateAndEventOnAPersonsStep_AllowsExactlyTheTable()
    {
        // A workflow's own approve step is answered with words alone, so Pause and Resume are
        // refused on it.
        AssertExactly(PersonStep(), new Dictionary<(RunStepState, StepEvent), RunStepState>
        {
            [(RunStepState.Waiting, StepEvent.Answer)] = RunStepState.Succeeded,
            [(RunStepState.Waiting, StepEvent.ContinueWithFeedback)] = RunStepState.Succeeded,
            [(RunStepState.Waiting, StepEvent.ContinueWithoutResolution)] = RunStepState.Succeeded,
            [(RunStepState.Waiting, StepEvent.Cancel)] = RunStepState.Cancelled,
            [(RunStepState.Waiting, StepEvent.Fail)] = RunStepState.Failed,
            [(RunStepState.Failed, StepEvent.Retry)] = RunStepState.Waiting,
            [(RunStepState.Interrupted, StepEvent.Retry)] = RunStepState.Waiting,
            [(RunStepState.Cancelled, StepEvent.Retry)] = RunStepState.Waiting,
        });
    }

    [Fact]
    public void To_EveryStateAndEventOnADecision_AllowsExactlyTheTable()
    {
        // Pause and Resume exist only at a decision, the approve step a loop inserts.
        AssertExactly(Decision(), new Dictionary<(RunStepState, StepEvent), RunStepState>
        {
            [(RunStepState.Waiting, StepEvent.Answer)] = RunStepState.Succeeded,
            [(RunStepState.Waiting, StepEvent.ContinueWithFeedback)] = RunStepState.Succeeded,
            [(RunStepState.Waiting, StepEvent.ContinueWithoutResolution)] = RunStepState.Succeeded,
            [(RunStepState.Waiting, StepEvent.Pause)] = RunStepState.Paused,
            [(RunStepState.Waiting, StepEvent.Cancel)] = RunStepState.Cancelled,
            [(RunStepState.Waiting, StepEvent.Fail)] = RunStepState.Failed,
            [(RunStepState.Paused, StepEvent.Resume)] = RunStepState.Waiting,
            [(RunStepState.Paused, StepEvent.Cancel)] = RunStepState.Cancelled,
            [(RunStepState.Failed, StepEvent.Retry)] = RunStepState.Waiting,
            [(RunStepState.Interrupted, StepEvent.Retry)] = RunStepState.Waiting,
            [(RunStepState.Cancelled, StepEvent.Retry)] = RunStepState.Waiting,
        });
    }

    [Fact]
    public void To_EveryStateAndEventOnALockedFilesDecision_AllowsExactlyTheTable()
    {
        // Answered by Allow or Drop, never by a loop's carry on (ADR-010, addendum of 2026-10-13).
        AssertExactly(Decision() with { Origin = RunStepOrigin.LockedFiles }, new Dictionary<(RunStepState, StepEvent), RunStepState>
        {
            [(RunStepState.Waiting, StepEvent.Answer)] = RunStepState.Succeeded,
            [(RunStepState.Waiting, StepEvent.Allow)] = RunStepState.Succeeded,
            [(RunStepState.Waiting, StepEvent.Drop)] = RunStepState.Succeeded,
            [(RunStepState.Waiting, StepEvent.Pause)] = RunStepState.Paused,
            [(RunStepState.Waiting, StepEvent.Cancel)] = RunStepState.Cancelled,
            [(RunStepState.Waiting, StepEvent.Fail)] = RunStepState.Failed,
            [(RunStepState.Paused, StepEvent.Resume)] = RunStepState.Waiting,
            [(RunStepState.Paused, StepEvent.Cancel)] = RunStepState.Cancelled,
            [(RunStepState.Failed, StepEvent.Retry)] = RunStepState.Waiting,
            [(RunStepState.Interrupted, StepEvent.Retry)] = RunStepState.Waiting,
            [(RunStepState.Cancelled, StepEvent.Retry)] = RunStepState.Waiting,
        });
    }

    [Fact]
    public void To_EveryStateAndEventOnTheLandStep_AllowsExactlyTheTable()
    {
        // The one step that cannot be cancelled once it has started: publishing half of the work is
        // worse than finishing it. It can still be interrupted.
        AssertExactly(LandStep(), new Dictionary<(RunStepState, StepEvent), RunStepState>
        {
            [(RunStepState.Waiting, StepEvent.Start)] = RunStepState.Running,
            [(RunStepState.Waiting, StepEvent.Cancel)] = RunStepState.Cancelled,
            [(RunStepState.Waiting, StepEvent.Fail)] = RunStepState.Failed,
            [(RunStepState.Waiting, StepEvent.Interrupt)] = RunStepState.Interrupted,
            [(RunStepState.Running, StepEvent.Finish)] = RunStepState.Succeeded,
            [(RunStepState.Running, StepEvent.Fail)] = RunStepState.Failed,
            [(RunStepState.Running, StepEvent.Interrupt)] = RunStepState.Interrupted,
            [(RunStepState.Failed, StepEvent.Retry)] = RunStepState.Waiting,
            [(RunStepState.Interrupted, StepEvent.Retry)] = RunStepState.Waiting,
            [(RunStepState.Cancelled, StepEvent.Retry)] = RunStepState.Waiting,
        });
    }

    [Fact]
    public void To_RunningLandStepCancelled_Refuses()
    {
        Assert.Null(StepMoveTable.To(LandStep() with { State = RunStepState.Running }, StepEvent.Cancel));
    }

    [Theory]
    [InlineData(RunStepKind.Prepare)]
    [InlineData(RunStepKind.Plan)]
    [InlineData(RunStepKind.Edit)]
    [InlineData(RunStepKind.Check)]
    [InlineData(RunStepKind.Review)]
    public void To_RunningStepOfAnyOtherKindCancelled_Cancels(RunStepKind kind)
    {
        var step = new RunStep
        {
            Name = kind.ToString(),
            Kind = kind,
            Performer = Workflow.PerformerOf(kind),
            State = RunStepState.Running,
        };

        Assert.Equal(RunStepState.Cancelled, StepMoveTable.To(step, StepEvent.Cancel));
    }

    [Fact]
    public void To_RunningLandStepInterrupted_Interrupts()
    {
        // A machine can switch off mid-publish, whatever a person may do.
        Assert.Equal(
            RunStepState.Interrupted,
            StepMoveTable.To(LandStep() with { State = RunStepState.Running }, StepEvent.Interrupt));
    }

    [Fact]
    public void To_RunningPrepareStepRunOutOfAllowance_Refuses()
    {
        // Only an agent's step spends the allowance; the tool's and the person's never do.
        Assert.Null(StepMoveTable.To(
            PrepareStep() with { State = RunStepState.Running }, StepEvent.RunOutOfAllowance));
    }

    [Theory]
    [InlineData(RunStepState.Failed)]
    [InlineData(RunStepState.Interrupted)]
    [InlineData(RunStepState.Cancelled)]
    public void To_RetryOfAToolsOrAnAgentsStep_Runs(RunStepState ended)
    {
        Assert.Equal(RunStepState.Running, StepMoveTable.To(AgentStep() with { State = ended }, StepEvent.Retry));
        Assert.Equal(RunStepState.Running, StepMoveTable.To(PrepareStep() with { State = ended }, StepEvent.Retry));
    }

    [Theory]
    [InlineData(RunStepState.Failed)]
    [InlineData(RunStepState.Interrupted)]
    [InlineData(RunStepState.Cancelled)]
    public void To_RetryOfAPersonsStep_Waits(RunStepState ended)
    {
        Assert.Equal(RunStepState.Waiting, StepMoveTable.To(PersonStep() with { State = ended }, StepEvent.Retry));
    }

    [Theory]
    [InlineData(RunStepState.Failed)]
    [InlineData(RunStepState.Interrupted)]
    [InlineData(RunStepState.Cancelled)]
    public void To_RetryOfALandStep_WaitsWhetherOrNotItStarted(RunStepState ended)
    {
        // The trial merge is tried while Land waits, so a retry puts it back to waiting whether or
        // not it had started; a Resolve can only be added in front of a waiting Land.
        Assert.Equal(
            RunStepState.Waiting,
            StepMoveTable.To(LandStep() with { State = ended, StartedAt = null }, StepEvent.Retry));
        Assert.Equal(
            RunStepState.Waiting,
            StepMoveTable.To(LandStep() with { State = ended }, StepEvent.Retry));
    }

    [Fact]
    public void To_PauseOnAWorkflowApproveStep_Refuses()
    {
        // Pause rests the run only at a loop's own decision, never at a workflow's approve step.
        Assert.Null(StepMoveTable.To(PersonStep(), StepEvent.Pause));
    }

    [Fact]
    public void To_ResumeOnAWorkflowApproveStep_Refuses()
    {
        Assert.Null(StepMoveTable.To(PersonStep() with { State = RunStepState.Paused }, StepEvent.Resume));
    }

    [Fact]
    public void To_PauseOnAPausedDecision_Refuses()
    {
        Assert.Null(StepMoveTable.To(Decision() with { State = RunStepState.Paused }, StepEvent.Pause));
    }

    private static void AssertExactly(
        RunStep step, IReadOnlyDictionary<(RunStepState, StepEvent), RunStepState> allowed)
    {
        var wrong = new List<string>();

        foreach (var state in Enum.GetValues<RunStepState>())
        {
            foreach (var @event in Enum.GetValues<StepEvent>())
            {
                var expected = allowed.TryGetValue((state, @event), out var to) ? to : (RunStepState?)null;
                var actual = StepMoveTable.To(step with { State = state }, @event);

                if (expected != actual)
                {
                    wrong.Add($"{state} {@event}: expected {expected?.ToString() ?? "refused"}, got {actual?.ToString() ?? "refused"}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    private static RunStep AgentStep() =>
        new() { Name = "Edit", Kind = RunStepKind.Edit, Performer = RunPerformer.Agent };

    private static RunStep CheckStep() =>
        new() { Name = "Check", Kind = RunStepKind.Check, Performer = RunPerformer.Agent };

    private static RunStep PrepareStep() =>
        new() { Name = "Prepare", Kind = RunStepKind.Prepare, Performer = RunPerformer.Tool };

    private static RunStep PersonStep() =>
        new() { Name = "Approve", Kind = RunStepKind.Approve, Performer = RunPerformer.Person };

    private static RunStep Decision() =>
        new()
        {
            Name = "Decide",
            Kind = RunStepKind.Approve,
            Performer = RunPerformer.Person,
            Origin = RunStepOrigin.ReviewLoop,
        };

    private static RunStep LandStep() =>
        new()
        {
            Name = "Land",
            Kind = RunStepKind.Land,
            Performer = RunPerformer.Tool,
            StartedAt = DateTimeOffset.UtcNow,
        };
}
