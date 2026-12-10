using System.Globalization;
using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed class WhatDidThisStepSay(IRunCoordinator runs, IStepCommits commits) : ICommand
{
    public CommandDescription Description { get; } = new(
        "what_did_this_step_say",
        "Gives what one step of a run recorded as its final write-up, such as a plan or a review's words, not what the agent said while it worked. A step that is still working, or recorded nothing, has empty words. Ask `how_is_this_run_going` for the step ids.",
        CommandGroup.Read,
        [
            new CommandInput("run", "The run's id.", true),
            new CommandInput("step", "The step's id.", true),
        ]);

    public async Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken)
    {
        var id = call.Inputs["run"];
        var run = runs.Find(id);

        if (run is null)
        {
            return CommandAnswer.Refused(
                RefusalKind.NoSuchThing, $"There is no run called '{id}'.");
        }

        if (!int.TryParse(
            call.Inputs["step"],
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var stepId))
        {
            return CommandAnswer.Refused(
                RefusalKind.WrongInput,
                "The input 'step' must be a whole number: the step's id.");
        }

        if (run.Steps.FirstOrDefault(step => step.Id == stepId) is not { } found)
        {
            var ids = string.Join(", ", run.Steps.Select(step => step.Id));

            return CommandAnswer.Refused(
                RefusalKind.NoSuchThing,
                $"Run '{id}' has no step with the id {stepId}. Its step ids are {ids}.");
        }

        // A run that never got a working copy has nothing sealed to read, so its step answers with
        // no words rather than a refusal about a copy this computer never held.
        if (string.IsNullOrEmpty(run.BaseBranch) || string.IsNullOrEmpty(run.BaseCommit))
        {
            return CommandAnswer.Of(Said(run, found, ""));
        }

        if (StepFiles.WorkingCopyOf(run) is not { } directory)
        {
            var sentence =
                $"This computer no longer holds run '{id}''s working copy, so what its steps wrote cannot be read here.";

            if (run.PullRequestNumber is { } number)
            {
                sentence += $" Its pull request is #{number}.";
            }

            return CommandAnswer.Refused(RefusalKind.NoSuchThing, sentence);
        }

        string words;

        try
        {
            words = await StepFiles.ReadWordsAsync(
                commits, directory, run, found, cancellationToken);
        }
        catch (GitCommandException ex)
        {
            var why = GitFailures.Explain(ex.Failure)
                ?? "git could not answer; the tool's log has what it said.";

            return CommandAnswer.Refused(
                RefusalKind.Failed, $"The step's words could not be read. {why}");
        }

        return CommandAnswer.Of(Said(run, found, words));
    }

    private static StepSaid Said(Run run, RunStep step, string words) => new()
    {
        Run = run.Id,
        CardNumber = run.CardNumber,
        Step = step.Id,
        Name = step.Name,
        Kind = step.Kind,
        State = step.State,
        Words = words,
    };
}
