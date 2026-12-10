using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;

namespace KnowledgeNetworkCode.Orchestration.Commands;

public sealed class WhichFilesDidThisRunChange(IRunCoordinator runs, IStepCommits commits) : ICommand
{
    public CommandDescription Description { get; } = new(
        "which_files_did_this_run_change",
        "Lists the files one run has changed so far, one row each with its path and whether it was added, changed or removed. It reads what the run's finished steps recorded, so a step still working is not in it, and it gives paths only, never what is in a file.",
        CommandGroup.Read,
        [new CommandInput("run", "The run's id.", true)]);

    public async Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken)
    {
        var id = call.Inputs["run"];
        var run = runs.Find(id);

        if (run is null)
        {
            return CommandAnswer.Refused(
                RefusalKind.NoSuchThing, $"There is no run called '{id}'.");
        }

        var baseBranch = run.BaseBranch;
        var baseCommit = run.BaseCommit;

        if (string.IsNullOrEmpty(baseBranch) || string.IsNullOrEmpty(baseCommit))
        {
            return CommandAnswer.Refused(
                RefusalKind.NoSuchThing,
                $"Run '{id}' has not been given a working copy, so there is nothing to list.");
        }

        var directory = run.Directory;

        if (string.IsNullOrEmpty(directory))
        {
            var sentence =
                $"Run '{id}' no longer has its working copy, because the tool lets one go some days after a run ends, so its changed files cannot be listed.";

            if (run.PullRequestNumber is { } number)
            {
                sentence += $" Its changes are in pull request #{number}.";
            }

            return CommandAnswer.Refused(RefusalKind.NoSuchThing, sentence);
        }

        if (!Directory.Exists(directory))
        {
            return CommandAnswer.Refused(
                RefusalKind.NoSuchThing,
                $"Run '{id}' has a working copy that is no longer on this computer, so its changed files cannot be listed.");
        }

        IReadOnlyList<ChangedFile> files;

        try
        {
            files = await commits.ChangedFilesAsync(
                directory, baseBranch, baseCommit, cancellationToken);
        }
        catch (GitCommandException ex)
        {
            // The folder can go between the look above and git's start: the let-go sweep, or a
            // person deleting it. That is the folder-gone answer, not a fault in git.
            if (!Directory.Exists(directory))
            {
                return CommandAnswer.Refused(
                    RefusalKind.NoSuchThing,
                    $"Run '{id}' has a working copy that is no longer on this computer, so its changed files cannot be listed.");
            }

            // Only the tool's own sentence for a failure it knows. git's own words can name a
            // folder on this computer, and an AI application is never told where a run's folder is.
            var why = GitFailures.Explain(ex.Failure) ?? "git could not answer; the tool's log has what it said.";

            return CommandAnswer.Refused(
                RefusalKind.Failed,
                $"What run '{id}' has changed could not be worked out. {why}");
        }

        return CommandAnswer.Of(new RunChangedFiles
        {
            Run = run.Id,
            CardNumber = run.CardNumber,
            Count = files.Count,
            Files = files,
        });
    }
}
