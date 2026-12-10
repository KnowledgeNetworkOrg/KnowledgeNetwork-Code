using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;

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

        var (standstill, position) = StandstillReading.Describe(run);
        RunQueue? queue = null;
        int? place = null;

        if (standstill == StandstillKind.WaitingToStart)
        {
            queue = runs.Queue();
            place = PlaceOf(queue.Waiting, run.Id);
        }

        var pause = StandstillReading.PauseOf(run, standstill, position);

        return Task.FromResult(CommandAnswer.Of(new RunStandstill
        {
            Run = run.Id,
            CardNumber = run.CardNumber,
            CardTitle = run.CardTitle,
            State = run.State,
            PullRequestNumber = run.PullRequestNumber,
            PullRequestUrl = run.PullRequestUrl,
            Standstill = standstill,
            Step = position is { } stepAt ? StandstillReading.StepOf(run.Steps[stepAt]) : null,
            Pause = pause,
            Queue = queue,
            PlaceInLine = place,
        }));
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
}
