using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Runs.StepMoves;

/// <summary>
/// Which moves a step may make: <c>docs/STEP_MOVES_SPEC.md</c> §2's table, as code.
/// </summary>
/// <remarks>
/// Decided by <c>ADR-009-step-moves-are-checked-and-recorded.md</c> §2. Anything the table does not
/// list is refused. It sees one step, so it says only whether that step may make a move, never
/// which step comes next; the store checks that every step before it is done.
/// </remarks>
public static class StepMoveTable
{
    /// <summary>The state a move leads to, or null when the table refuses it.</summary>
    public static RunStepState? To(RunStep step, StepEvent @event) => (step.State, @event) switch
    {
        // Only a person answers. A person's step never runs, so it is never started, never running,
        // and never moved by the tool stopping.
        (_, StepEvent.Answer or StepEvent.ContinueWithFeedback or StepEvent.ContinueWithoutResolution
            or StepEvent.Allow or StepEvent.Drop or StepEvent.Pause)
            when step.Performer != RunPerformer.Person => null,
        (_, StepEvent.Start or StepEvent.Interrupt) when step.Performer == RunPerformer.Person => null,
        (RunStepState.Running, _) when step.Performer == RunPerformer.Person => null,

        // Only an agent's step runs out of allowance: the tool's and the person's steps do not spend it.
        (_, StepEvent.RunOutOfAllowance) when step.Performer != RunPerformer.Agent => null,

        // Only a Check says FAIL and goes round (ADR-008 §3).
        (_, StepEvent.RequestFix) when step.Kind != RunStepKind.Check => null,

        // Pause and Resume exist only at a decision.
        (_, StepEvent.Pause or StepEvent.Resume) when !LoopRules.IsDecision(step) => null,

        // Allow and Drop are a locked-files decision stored before it carried concerns; a decision
        // carrying them is answered by its own choice, with each file's answer written beside it.
        (_, StepEvent.Allow or StepEvent.Drop) when !StoredLockedFilesDecision(step) => null,
        (_, StepEvent.ContinueWithFeedback or StepEvent.ContinueWithoutResolution)
            when StoredLockedFilesDecision(step) => null,

        (RunStepState.Waiting, StepEvent.Start) => RunStepState.Running,
        (RunStepState.Waiting, StepEvent.Answer or StepEvent.ContinueWithFeedback or StepEvent.ContinueWithoutResolution
            or StepEvent.Allow or StepEvent.Drop) => RunStepState.Succeeded,
        (RunStepState.Waiting, StepEvent.Pause) => RunStepState.Paused,
        (RunStepState.Waiting, StepEvent.Cancel) => RunStepState.Cancelled,
        (RunStepState.Waiting, StepEvent.Fail) => RunStepState.Failed,
        (RunStepState.Waiting, StepEvent.Interrupt) => RunStepState.Interrupted,

        (RunStepState.Running, StepEvent.Finish) => RunStepState.Succeeded,
        (RunStepState.Running, StepEvent.RequestFix) => RunStepState.FixRequested,
        (RunStepState.Running, StepEvent.Fail) => RunStepState.Failed,
        (RunStepState.Running, StepEvent.Interrupt) => RunStepState.Interrupted,
        (RunStepState.Running, StepEvent.RunOutOfAllowance) => RunStepState.Interrupted,

        // Publishing half of the work is worse than finishing it (#186). It can still be interrupted.
        (RunStepState.Running, StepEvent.Cancel) when step.Kind != RunStepKind.Land => RunStepState.Cancelled,

        (RunStepState.Paused, StepEvent.Resume) => RunStepState.Waiting,
        (RunStepState.Paused, StepEvent.Cancel) when LoopRules.IsDecision(step) => RunStepState.Cancelled,

        // A person's step never runs: it waits until it is answered, so a retry puts it back there.
        // A Land step goes back to waiting too, so the trial merge is tried again before it lands
        // and a Resolve can be added in front of it.
        (RunStepState.Failed or RunStepState.Interrupted or RunStepState.Cancelled, StepEvent.Retry) =>
            step.Performer == RunPerformer.Person || step.Kind == RunStepKind.Land
                ? RunStepState.Waiting
                : RunStepState.Running,

        _ => null,
    };

    private static bool StoredLockedFilesDecision(RunStep step) =>
        step.Origin == RunStepOrigin.LockedFiles && step.Concerns is null;
}
