using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// Makes, keeps and rebuilds each run's working copy.
/// </summary>
public sealed class RunWorkspaces(
    IRunStore runs,
    IWorkspaceProvider workspaces,
    StepMoveRecording stepMoves,
    StepStopping stepStopping,
    IOptionsMonitor<RunOptions> runOptions,
    TimeProvider time,
    ILogger<RunWorkspaces> logger)
{
    /// <summary>Prepare is always the first step; ADR-004 fixes it there, as it fixes land last.</summary>
    internal const int PreparePosition = 0;

    /// <summary>
    /// Working copies, kept beside the runs rather than inside them. Releasing one needs details
    /// — which shared clone it hangs off — that nobody looking at a run should have to see.
    /// </summary>
    private readonly ConcurrentDictionary<string, Workspace> _workspaces =
        new(StringComparer.OrdinalIgnoreCase);

    internal Workspace? Take(Run run) =>
        _workspaces.TryRemove(run.Id, out var held) ? held : RebuildWorkspace(run);

    internal Workspace? Find(Run run) =>
        _workspaces.TryGetValue(run.Id, out var held) ? held : RebuildWorkspace(run);

    /// <summary>
    /// The <c>prepare</c> step: a fresh copy of the repository, on a branch of its own.
    /// </summary>
    /// <returns>Whether the run should carry on.</returns>
    internal async Task<bool> PrepareAsync(string runId, CancellationToken stopping)
    {
        var limit = runOptions.CurrentValue.PrepareLimit;

        using var timed = new CancellationTokenSource(TimeSpan.FromMinutes(limit), time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stopping, timed.Token);

        try
        {
            var current = runs.Find(runId);

            if (current is null)
            {
                // Discarded while the step was queued. Nothing to prepare, nowhere to report to.
                return false;
            }

            var workspace = await workspaces.CreateAsync(
                new WorkspaceRequest
                {
                    Repository = current.Repository,
                    CardNumber = current.CardNumber,
                    CardTitle = current.CardTitle,
                },
                linked.Token);

            _workspaces[runId] = workspace;

            // Null when the run was discarded while it copied, or the move was refused, which is logged.
            return stepMoves.Moving(
                runId,
                PreparePosition,
                StepEvent.Finish,
                $"Copied the repository and cut {workspace.Branch} from {workspace.BaseBranch} "
                + $"at {workspace.BaseCommit[..7]}.",
                otherChanges: run => run with
                {
                    Branch = workspace.Branch,
                    Directory = workspace.Directory,
                    BaseBranch = workspace.BaseBranch,
                    BaseCommit = workspace.BaseCommit,
                }) is not null;
        }
        catch (OperationCanceledException) when (timed.IsCancellationRequested && !stopping.IsCancellationRequested)
        {
            logger.LogWarning("Run {RunId} ran out of time preparing its working copy", runId);

            await stepStopping.StopAsync(
                runId,
                PreparePosition,
                $"Preparing the working copy ran out of time after {RunOptions.AsMinutes(limit)}. "
                    + "Run the card again.",
                stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            await stepStopping.StopAsync(
                runId, PreparePosition, "The application stopped before the copy finished.", stopping, @event: StepEvent.Interrupt);
        }
        catch (GitCommandException ex)
        {
            // Its Explanation, not its Message. The message is the command line and git's own
            // words; the explanation is the sentence written for whoever is looking at the board,
            // which is the only audience a failed step has.
            logger.LogWarning(ex, "Run {RunId} could not be prepared", runId);

            await stepStopping.StopAsync(runId, PreparePosition, ex.Explanation, stopping);
        }
        catch (WorkspaceException ex)
        {
            // This one is written as a sentence to begin with, because it is only ever raised for
            // a request that was wrong before anything was attempted, or for a wait behind another
            // run that went on too long.
            logger.LogWarning(ex, "Run {RunId} could not be prepared", runId);

            await stepStopping.StopAsync(runId, PreparePosition, ex.Message, stopping);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} could not be prepared", runId);

            await stepStopping.StopAsync(runId, PreparePosition, $"Preparing the working copy failed: {ex.Message}", stopping);
        }

        return false;
    }

    /// <summary>
    /// The handle to a run's working copy, rebuilt from what was stored when it was made.
    /// </summary>
    /// <remarks>
    /// Handles are held in memory, so a run started before the tool last restarted has none here,
    /// while its folder is still on disk. Null when the run never got a working copy — it failed
    /// at <c>prepare</c> — or when its stored repository name is unusable, which is logged: the
    /// run is still forgotten either way.
    /// </remarks>
    private Workspace? RebuildWorkspace(Run run)
    {
        if (run is not { Directory: { } directory, Branch: { } branch, BaseBranch: { } baseBranch, BaseCommit: { } baseCommit })
        {
            return null;
        }

        try
        {
            return workspaces.Rebuild(run.Repository, directory, branch, baseBranch, baseCommit, run.StartedAt);
        }
        catch (WorkspaceException ex)
        {
            logger.LogWarning(ex, "Could not rebuild the working copy for run {RunId}", run.Id);

            return null;
        }
    }
}
