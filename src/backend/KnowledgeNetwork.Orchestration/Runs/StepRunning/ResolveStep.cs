using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs.StepRunning;

/// <summary>
/// Runs a Resolve step: it starts the base merge, commits it when it is clean, and otherwise hands
/// the agent the files it conflicted in.
/// </summary>
/// <remarks>
/// The merge is the one thing the step runner cannot reach, so every way out of a Resolve closes it
/// here. Keeping it to one method means a new exit cannot forget the close.
/// </remarks>
public sealed class ResolveStep(
    IBaseMerge baseMerge,
    IStepCommits commits,
    IRunRecordFile record,
    ILogger<ResolveStep> logger)
{
    /// <summary>Runs the ordinary step, handed the conflicted files and a check before its commit.</summary>
    internal delegate Task<AgentStepResult> OrdinaryStepAsync(
        IReadOnlyList<string> conflicted,
        BeforeCommitAsync? beforeCommit);

    /// <summary>
    /// Asked once after the judgement and before the words file and the record are written. It may
    /// replace the judgement.
    /// </summary>
    internal delegate Task<StepJudgement> BeforeCommitAsync(
        WatchedAgent watched,
        StepJudgement judged);

    internal async Task<AgentStepResult> RunAsync(
        Run run,
        int position,
        OrdinaryStepAsync runOrdinary,
        CancellationToken cancellationToken,
        CancellationToken stoppingToken)
    {
        var step = run.Steps[position];
        var directory = run.Directory!;
        var stepBase = await commits.HeadAsync(directory, cancellationToken);

        IReadOnlyList<string> conflicted;

        try
        {
            conflicted = await baseMerge.StartAsync(run, cancellationToken);

            if (conflicted.Count == 0)
            {
                var clean = await CommitCleanMergeAsync(
                    run, position, step, stepBase, directory, stoppingToken);

                await CloseUnlessResolvedAsync(directory, clean.Succeeded);

                return clean;
            }
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not merge the base into its Resolve step", run.Id);

            await CloseUnlessResolvedAsync(directory, resolved: false);

            return new AgentStepResult
            {
                Succeeded = false,
                Detail = ex.Explanation,
                Outcome = AgentOutcome.CouldNotRun,
            };
        }
        catch
        {
            await CloseUnlessResolvedAsync(directory, resolved: false);

            throw;
        }

        BeforeCommitAsync beforeCommit = async (watched, judged) =>
        {
            if (watched.Outcome != AgentOutcome.Succeeded)
            {
                await CloseUnlessResolvedAsync(directory, resolved: false);
                return judged;
            }

            var left = baseMerge.MarkersIn(directory, conflicted);

            if (left.Count > 0)
            {
                await CloseUnlessResolvedAsync(directory, resolved: false);

                return new StepJudgement(
                    false, true, $"the agent left conflict markers in {FileListText.FilesNamed(left)}");
            }

            // The step's own commit concludes the merge, so it stays open.
            return judged;
        };

        try
        {
            var result = await runOrdinary(conflicted, beforeCommit);

            // Failing makes the close below run, so a lost commit cannot leave the merge open
            // for the next step's commit to conclude.
            if (result.Succeeded && result.Commit is null)
            {
                result = result with
                {
                    Succeeded = false,
                    Detail = "The resolve step failed: its commit could not be written, so its "
                        + "merge was closed and the resolution was not kept. Retry it to resolve again.",
                };
            }

            await CloseUnlessResolvedAsync(directory, result.Succeeded);

            return result;
        }
        catch
        {
            await CloseUnlessResolvedAsync(directory, resolved: false);

            throw;
        }
    }

    /// <summary>Closes any merge a cancel or a stop left open, before a cancel commit can seal it.</summary>
    internal Task CloseAsync(string directory) => CloseUnlessResolvedAsync(directory, resolved: false);

    /// <summary>
    /// Closes the merge unless the step's own commit is about to conclude it. A token that is not
    /// cancelled is used, so a person's cancel cannot leave a half-merge behind.
    /// </summary>
    private async Task CloseUnlessResolvedAsync(string directory, bool resolved)
    {
        if (!resolved)
        {
            await baseMerge.CloseAnyAsync(directory, CancellationToken.None);
        }
    }

    /// <summary>
    /// A Resolve whose base merge is clean now: no agent runs, and the merge is committed as it
    /// stands, so the branch carries what the base added. When git refuses the commit the result
    /// fails instead, and <see cref="RunAsync"/> closes the merge.
    /// </summary>
    private async Task<AgentStepResult> CommitCleanMergeAsync(
        Run run,
        int position,
        RunStep step,
        string stepBase,
        string directory,
        CancellationToken stoppingToken)
    {
        var detail = $"The base branch {run.BaseBranch} merged without a conflict this time.";

        var wordsFile = StepFiles.PathOf(run, step.Id, step);
        var wroteWords = await StepFiles.WriteWordsAsync(
            directory, wordsFile, detail, null, logger, run.Id, stoppingToken);

        string? commit = null;

        try
        {
            commit = await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = $"Merge {run.BaseBranch} {Card(run)}",
                    StageEverything = true,
                    AlsoStage = [record.PathOf(run), wordsFile],
                    Trailers = StepTrailers.For(
                        run,
                        step.Name.ToLowerInvariant(),
                        step.Id,
                        position,
                        stepBase,
                        StepOutcome.Succeeded,
                        attempt: step.Attempt,
                        cause: StepTrailers.CauseOf(step.Attempt)),
                },
                stoppingToken);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not commit its {Step} step", run.Id, step.Name);
        }

        if (commit is not null && run.Branch is { Length: > 0 } branch)
        {
            await commits.PushAsync(directory, branch, stoppingToken);
        }

        if (commit is null)
        {
            detail = $"The base branch {run.BaseBranch} merged without a conflict this time, but the "
                + "merge could not be committed, so it was closed. Retry it to merge again.";
        }

        if (!wroteWords)
        {
            detail += " Its words could not be written to its file.";
        }

        return new AgentStepResult
        {
            Succeeded = commit is not null,
            Detail = detail,
            Commit = commit,
            Outcome = AgentOutcome.Succeeded,
        };
    }

    /// <summary>
    /// The card as a subject names it: <c>#31 — The agent steps</c>, or <c>card</c>.
    /// </summary>
    private static string Card(Run run)
    {
        var card = run.CardNumber is { } number ? $"#{number}" : "card";
        var title = run.CardTitle.Length > 0 ? $" — {run.CardTitle}" : "";

        return $"{card}{title}";
    }
}
