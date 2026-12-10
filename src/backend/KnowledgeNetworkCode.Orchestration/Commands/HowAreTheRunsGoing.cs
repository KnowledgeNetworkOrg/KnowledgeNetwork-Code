using System.Globalization;
using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed class HowAreTheRunsGoing(IRunCoordinator runs) : ICommand
{
    public CommandDescription Description { get; } = new(
        "how_are_the_runs_going",
        "Lists every run on this computer, newest first, with a count for each state, the queue and the step each run stands at.",
        CommandGroup.Read,
        [
            new CommandInput(
                "state",
                "Only list runs in this state: Working, Idle, Queued, Paused, Failed, Interrupted, Cancelled or Finished.",
                false),
            new CommandInput("card", "Only list runs of this card number.", false),
        ]);

    public Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken)
    {
        RunState? state = null;
        int? card = null;

        if (Given(call, "state") is { } stateText)
        {
            if (!IsRunState(stateText, out var parsedState))
            {
                return Task.FromResult(CommandAnswer.Refused(
                    RefusalKind.WrongInput,
                    $"'{stateText}' is not one of the eight run states: Working, Idle, Queued, Paused, Failed, Interrupted, Cancelled or Finished."));
            }

            state = parsedState;
        }

        if (Given(call, "card") is { } cardText)
        {
            if (!int.TryParse(cardText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedCard))
            {
                return Task.FromResult(CommandAnswer.Refused(
                    RefusalKind.WrongInput, $"'{cardText}' is not a card number."));
            }

            card = parsedCard;
        }

        var all = runs.All();
        var counts = Enum.GetValues<RunState>()
            .Select(one => new StateCount
            {
                State = one,
                Count = all.Count(run => run.State == one),
            })
            .ToList();
        var rows = all
            .Where(run => state is null || run.State == state)
            .Where(run => card is null || run.CardNumber == card)
            .OrderByDescending(run => run.StartedAt)
            .Select(Row)
            .ToList();

        return Task.FromResult(CommandAnswer.Of(new RunsOverview
        {
            Counts = counts,
            Queue = runs.Queue(),
            Runs = rows,
        }));
    }

    private static RunOverviewRow Row(Run run)
    {
        var (standstill, _) = StandstillReading.Describe(run);
        var position = run.CurrentPosition;

        return new RunOverviewRow
        {
            Run = run.Id,
            Repository = run.Repository,
            CardNumber = run.CardNumber,
            CardTitle = run.CardTitle,
            State = run.State,
            Standstill = standstill,
            WaitsOnThePerson = StandstillReading.WaitsOnThePerson(standstill),
            Step = position is { } at ? run.Steps[at].Name : null,
            StepNumber = position + 1,
            StepCount = position is null ? null : run.Steps.Count,
            PullRequestNumber = run.PullRequestNumber,
            PullRequestUrl = run.PullRequestUrl,
            StartedAt = run.StartedAt,
            FinishedAt = run.FinishedAt,
        };
    }

    private static string? Given(CommandCall call, string name) =>
        call.Inputs.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;

    private static bool IsRunState(string text, out RunState state) =>
        Enum.TryParse(text, ignoreCase: true, out state)
        && Enum.IsDefined(state)
        && string.Equals(state.ToString(), text, StringComparison.OrdinalIgnoreCase);
}
