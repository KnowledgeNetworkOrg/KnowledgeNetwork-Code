using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

/// <summary>What a run stands still on, read one way wherever a command needs it.</summary>
internal static class StandstillReading
{
#pragma warning disable CS8524 // An unnamed state cannot reach here, but a new named one must be an error.
    public static (StandstillKind Standstill, int? Position) Describe(Run run) =>
        run.State switch
        {
            RunState.Working => (StandstillKind.NotStandingStill, run.CurrentPosition),
            RunState.Queued => (StandstillKind.WaitingToStart, run.CurrentPosition),
            RunState.Idle => IdleStandstill(run),
            RunState.Paused => (StandstillKind.PausedByThePerson, FirstIn(run, RunStepState.Paused)),
            RunState.Failed => (StandstillKind.Failed, FirstIn(run, RunStepState.Failed)),
            RunState.Interrupted => (StandstillKind.Interrupted, FirstIn(run, RunStepState.Interrupted)),
            RunState.Cancelled => (StandstillKind.Cancelled, FirstIn(run, RunStepState.Cancelled)),
            RunState.Finished => (StandstillKind.Finished, null),
        };
#pragma warning restore CS8524

    public static StandstillStep StepOf(RunStep step) => new(
        step.Id,
        step.Name,
        step.Kind,
        step.Stage,
        step.Performer,
        step.State,
        step.Round,
        step.Attempt,
        step.Detail);

    public static PauseFacts? PauseOf(Run run, StandstillKind standstill, int? position)
    {
        if (position is { } at
            && (standstill == StandstillKind.PausedByThePerson
                || (standstill == StandstillKind.AsksThePerson && LoopRules.IsDecision(run.Steps[at]))))
        {
            return run.Pauses.FirstOrDefault(one => one.Position == at);
        }

        return null;
    }

    public static bool WaitsOnThePerson(StandstillKind standstill) =>
        standstill is StandstillKind.AsksThePerson or StandstillKind.PausedByThePerson;

    private static (StandstillKind Standstill, int? Position) IdleStandstill(Run run) =>
        run.CurrentPosition is { } at && run.Steps[at].Performer == RunPerformer.Person
            ? (StandstillKind.AsksThePerson, at)
            : (StandstillKind.NothingRunsTheNextStep, run.CurrentPosition);

    private static int? FirstIn(Run run, RunStepState state)
    {
        for (var position = 0; position < run.Steps.Count; position++)
        {
            if (run.Steps[position].State == state)
            {
                return position;
            }
        }

        return null;
    }
}
