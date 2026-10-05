using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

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
            [(RunStepState.Failed, StepEvent.Resume)] = RunStepState.Running,
            [(RunStepState.Interrupted, StepEvent.Resume)] = RunStepState.Running,
            [(RunStepState.Cancelled, StepEvent.Resume)] = RunStepState.Running,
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
            [(RunStepState.Failed, StepEvent.Resume)] = RunStepState.Running,
            [(RunStepState.Interrupted, StepEvent.Resume)] = RunStepState.Running,
            [(RunStepState.Cancelled, StepEvent.Resume)] = RunStepState.Running,
        });
    }

    [Fact]
    public void To_EveryStateAndEventOnAPersonsStep_AllowsExactlyTheTable()
    {
        // A person's step is the one that is answered, and it never runs: it waits until it is
        // answered, so a resume puts it back to waiting, where it can be answered again, and no
        // move leaves from running. The tool stopping never moves it.
        AssertExactly(PersonStep(), new Dictionary<(RunStepState, StepEvent), RunStepState>
        {
            [(RunStepState.Waiting, StepEvent.Answer)] = RunStepState.Succeeded,
            [(RunStepState.Waiting, StepEvent.Continue)] = RunStepState.Succeeded,
            [(RunStepState.Waiting, StepEvent.Accept)] = RunStepState.Succeeded,
            [(RunStepState.Waiting, StepEvent.Cancel)] = RunStepState.Cancelled,
            [(RunStepState.Waiting, StepEvent.Fail)] = RunStepState.Failed,
            [(RunStepState.Failed, StepEvent.Resume)] = RunStepState.Waiting,
            [(RunStepState.Interrupted, StepEvent.Resume)] = RunStepState.Waiting,
            [(RunStepState.Cancelled, StepEvent.Resume)] = RunStepState.Waiting,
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
            [(RunStepState.Failed, StepEvent.Resume)] = RunStepState.Running,
            [(RunStepState.Interrupted, StepEvent.Resume)] = RunStepState.Running,
            [(RunStepState.Cancelled, StepEvent.Resume)] = RunStepState.Running,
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
    public void To_ResumeOfAToolsOrAnAgentsStep_Runs(RunStepState ended)
    {
        Assert.Equal(RunStepState.Running, StepMoveTable.To(AgentStep() with { State = ended }, StepEvent.Resume));
        Assert.Equal(RunStepState.Running, StepMoveTable.To(PrepareStep() with { State = ended }, StepEvent.Resume));
    }

    [Theory]
    [InlineData(RunStepState.Failed)]
    [InlineData(RunStepState.Interrupted)]
    [InlineData(RunStepState.Cancelled)]
    public void To_ResumeOfAPersonsStep_Waits(RunStepState ended)
    {
        Assert.Equal(RunStepState.Waiting, StepMoveTable.To(PersonStep() with { State = ended }, StepEvent.Resume));
    }

    [Theory]
    [InlineData(RunStepState.Failed)]
    [InlineData(RunStepState.Interrupted)]
    [InlineData(RunStepState.Cancelled)]
    public void To_ResumeOfALandStepThatNeverStarted_Waits(RunStepState ended)
    {
        // A Land that never started has no starting point, and its trial merge is tried while it
        // waits, so a resume puts it back to waiting rather than running.
        Assert.Equal(
            RunStepState.Waiting,
            StepMoveTable.To(LandStep() with { State = ended, StartedAt = null }, StepEvent.Resume));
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

    private static RunStep LandStep() =>
        new()
        {
            Name = "Land",
            Kind = RunStepKind.Land,
            Performer = RunPerformer.Tool,
            StartedAt = DateTimeOffset.UtcNow,
        };
}
