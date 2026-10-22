using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>The commits a retry writes: what the ended attempt left, and the go-back.</summary>
public sealed class RetryCommits(
    IStepCommits commits,
    IBaseMerge baseMerge)
{
    /// <summary>
    /// Restores the starting point's files and marks the go-back with a commit whose tree equals it.
    /// Nothing is reset and nothing is force-pushed.
    /// </summary>
    internal async Task GoBackAsync(Run run, int position, RunStep step, string directory, string name, int attempt, CancellationToken token)
    {
        var tip = await commits.HeadAsync(directory, token);

        await commits.RestoreAsync(directory, step.StartCommit!, token);

        try
        {
            await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = $"Retry {name} {AgentStepRunner.Card(run)} — attempt {attempt + 1}",
                    StageEverything = true,
                    Trailers = StepTrailers.ForRetry(run, name, step.Id, position, step.StartCommit!, attempt + 1),
                },
                token);
        }
        catch
        {
            // Put the files back as the ended attempt left them, or the next retry would commit
            // this restore as that attempt's leftovers.
            await commits.RestoreAsync(directory, tip, CancellationToken.None);

            throw;
        }

        if (run.Branch is { Length: > 0 } branch)
        {
            // A push that fails is logged inside PushAsync and does not stop the retry.
            await commits.PushAsync(directory, branch, token);
        }
    }

    /// <summary>
    /// Puts a retried Review's partner's words file and the run's record file back from the branch's
    /// last commit, so what the ended attempt left holds neither the removal nor the rebuilt record.
    /// </summary>
    internal Task RestorePartnerAsync(Run run, int position, string directory, CancellationToken token) =>
        ReviewerIsolation.RestoreAsync(run, position, directory, commits, token);

    /// <summary>
    /// Commits what the ended attempt left in the working copy, marked with the step's own ending:
    /// the outcome word for its state, and this attempt's number and cause.
    /// </summary>
    internal async Task CommitLeftBehindAsync(
        Run run,
        int position,
        RunStep step,
        string directory,
        int attempt,
        CancellationToken token)
    {
        var outcome = step.State switch
        {
            RunStepState.Failed => StepOutcome.Failed,
            RunStepState.Interrupted => StepOutcome.Interrupted,
            _ => StepOutcome.Cancelled,
        };

        var name = RunCoordinator.Name(step);

        // A Resolve killed mid-merge leaves the merge open. Closing it first keeps this commit from
        // concluding the merge, which would fold the base branch into the branch as its ancestor.
        await baseMerge.CloseAnyAsync(directory, token);

        var stepBase = await commits.HeadAsync(directory, token);

        await commits.WriteAsync(
            new StepCommitRequest
            {
                Directory = directory,
                Subject = $"Left behind by {name} {AgentStepRunner.Card(run)} — attempt {attempt}",
                StageEverything = true,
                Trailers = StepTrailers.For(
                    run,
                    name,
                    step.Id,
                    position,
                    stepBase,
                    outcome,
                    attempt: attempt,
                    cause: StepTrailers.CauseOf(attempt)),
            },
            token);

        if (run.Branch is { Length: > 0 } branch)
        {
            await commits.PushAsync(directory, branch, token);
        }
    }
}
