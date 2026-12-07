using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed class WhyIsThisRunWaiting(IRunCoordinator runs) : ICommand
{
    public CommandDescription Description { get; } = new(
        "why_is_this_run_waiting",
        "Says whether a run stands still and why.",
        CommandGroup.Read,
        [new CommandInput("run", "The run's id.", true)]);

    public Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken)
    {
        var id = call.Inputs["run"];
        var run = runs.Find(id);

        if (run is null)
        {
            return Task.FromResult(CommandAnswer.Refused(
                RefusalKind.NoSuchThing, $"There is no run called '{id}'."));
        }

        var (standstill, position) = Describe(run);
        RunQueue? queue = null;
        int? place = null;

        if (standstill == StandstillKind.WaitingToStart)
        {
            queue = runs.Queue();
            place = PlaceOf(queue.Waiting, run.Id);
        }

        PauseFacts? pause = null;

        if (position is { } at
            && (standstill == StandstillKind.PausedByThePerson
                || (standstill == StandstillKind.AsksThePerson && LoopRules.IsDecision(run.Steps[at]))))
        {
            pause = run.Pauses.FirstOrDefault(one => one.Position == at);
        }

        return Task.FromResult(CommandAnswer.Of(new RunStandstill
        {
            Run = run.Id,
            CardNumber = run.CardNumber,
            CardTitle = run.CardTitle,
            State = run.State,
            PullRequestNumber = run.PullRequestNumber,
            PullRequestUrl = run.PullRequestUrl,
            Standstill = standstill,
            Step = position is { } stepAt ? StepOf(run.Steps[stepAt]) : null,
            Pause = pause,
            Queue = queue,
            PlaceInLine = place,
        }));
    }

#pragma warning disable CS8524 // An unnamed state cannot reach here, but a new named one must be an error.
    private static (StandstillKind Standstill, int? Position) Describe(Run run) =>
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

    private static int? PlaceOf(IReadOnlyList<string> waiting, string id)
    {
        for (var position = 0; position < waiting.Count; position++)
        {
            if (waiting[position] == id)
            {
                return position + 1;
            }
        }

        return null;
    }

    private static StandstillStep StepOf(RunStep step) => new(
        step.Id,
        step.Name,
        step.Kind,
        step.Stage,
        step.Performer,
        step.State,
        step.Round,
        step.Attempt,
        step.Detail);
}
