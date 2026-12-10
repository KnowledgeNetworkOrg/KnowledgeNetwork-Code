using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed class HowIsThisRunGoing(IRunCoordinator runs) : ICommand
{
    public CommandDescription Description { get; } = new(
        "how_is_this_run_going",
        "Gives one run's facts and a row for each of its steps with its state and one-sentence detail, but not what the steps wrote; ask `what_did_this_step_say` for one step's words.",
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

        var (standstill, _) = StandstillReading.Describe(run);

        return Task.FromResult(CommandAnswer.Of(new RunDetail
        {
            Id = run.Id,
            Repository = run.Repository,
            CardNumber = run.CardNumber,
            CardTitle = run.CardTitle,
            Branch = run.Branch,
            BaseBranch = run.BaseBranch,
            Agent = run.Agent,
            Level = run.Level,
            State = run.State,
            Standstill = standstill,
            PullRequestNumber = run.PullRequestNumber,
            PullRequestUrl = run.PullRequestUrl,
            StartedAt = run.StartedAt,
            FinishedAt = run.FinishedAt,
            Steps = [.. run.Steps.Select(Step)],
        }));
    }

    private static StepRow Step(RunStep step) => new()
    {
        Id = step.Id,
        Name = step.Name,
        Kind = step.Kind,
        Stage = step.Stage,
        Performer = step.Performer,
        State = step.State,
        Round = step.Round,
        Attempt = step.Attempt,
        StartedAt = step.StartedAt,
        FinishedAt = step.FinishedAt,
        Detail = step.Detail,
        CheckVerdict = step.CheckVerdict,
        ReviewVerdict = step.ReviewVerdict,
        ReviewerRole = step.ReviewerRole,
    };
}
