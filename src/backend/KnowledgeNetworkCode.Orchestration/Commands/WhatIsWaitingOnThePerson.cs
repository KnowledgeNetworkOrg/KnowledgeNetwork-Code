using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed class WhatIsWaitingOnThePerson(IRunCoordinator runs) : ICommand
{
    public CommandDescription Description { get; } = new(
        "what_is_waiting_on_the_person",
        "Lists every run that stands waiting for the person, with what it asks and the choices; an outside card's full text is left out, ask `why_is_this_run_waiting` for it.",
        CommandGroup.Read,
        []);

    public Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken)
    {
        var waiting = new List<WaitingRun>();

        foreach (var run in runs.All().OrderByDescending(run => run.StartedAt))
        {
            if (Row(run) is { } row)
            {
                waiting.Add(row);
            }
        }

        return Task.FromResult(CommandAnswer.Of(new WaitingRuns
        {
            Count = waiting.Count,
            Runs = waiting,
        }));
    }

    private static WaitingRun? Row(Run run)
    {
        var (standstill, position) = StandstillReading.Describe(run);

        if (!StandstillReading.WaitsOnThePerson(standstill) || position is not { } at)
        {
            return null;
        }

        var pause = StandstillReading.PauseOf(run, standstill, at);

        if (pause is not null)
        {
            pause = pause with
            {
                Concerns = [.. pause.Concerns.Select(concern => concern with { CardText = null })],
            };
        }

        return new WaitingRun
        {
            Run = run.Id,
            Repository = run.Repository,
            CardNumber = run.CardNumber,
            CardTitle = run.CardTitle,
            State = run.State,
            Standstill = standstill,
            Step = StandstillReading.StepOf(run.Steps[at]),
            Pause = pause,
        };
    }
}
