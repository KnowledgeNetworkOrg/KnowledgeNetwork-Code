using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>
/// Starts runs and moves them along their five steps.
/// </summary>
/// <remarks>
/// <b>Only <c>prepare</c> is implemented.</b> The other four exist, are drawn, and stay waiting,
/// because the agent runner and the landing step are not built yet. That is deliberate rather
/// than a gap left by accident: the run board is only worth anything if unreached steps are
/// visible, so the honest way to prove it is to show four of them genuinely unreached.
/// </remarks>
public interface IRunCoordinator
{
    /// <summary>
    /// Records a new run and starts its first step. Returns as soon as the run exists, not when
    /// it finishes — a first clone of a large repository takes minutes, and nothing should wait
    /// on that to draw a card.
    /// </summary>
    Task<Run> StartAsync(StartRunRequest request, CancellationToken cancellationToken = default);

    IReadOnlyList<Run> All();

    Run? Find(string id);

    /// <summary>
    /// Forgets a run and deletes its working copy.
    /// </summary>
    /// <returns>False if there is no such run.</returns>
    Task<bool> DiscardAsync(string id, CancellationToken cancellationToken = default);
}

public sealed class RunCoordinator(
    IRunStore runs,
    IWorkspaceProvider workspaces,
    ILogger<RunCoordinator> logger) : IRunCoordinator, IDisposable
{
    /// <summary>
    /// Working copies, kept beside the runs rather than inside them. Releasing one needs details
    /// — which shared clone it hangs off — that nobody looking at a run should have to see.
    /// </summary>
    private readonly ConcurrentDictionary<string, Workspace> _workspaces =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Steps outlive the web request that asked for them, so they must not be cancelled when it
    /// ends. They are cancelled when the application stops, which is the only time it is right.
    /// </summary>
    private readonly CancellationTokenSource _stopping = new();

    public Task<Run> StartAsync(StartRunRequest request, CancellationToken cancellationToken = default)
    {
        var run = runs.Add(new Run
        {
            Id = WorkspaceNames.NewId(),
            Repository = request.Repository.Trim(),
            CardNumber = request.CardNumber,
            CardTitle = request.CardTitle?.Trim() ?? "",
            CardUrl = request.CardUrl,
            ItemId = request.ItemId,
            StartedAt = DateTimeOffset.UtcNow,
            Steps = RunSteps.Initial(),
        }
        // Marked as under way here rather than in the background step, so a run is never briefly
        // shown as idle in the instant between being created and its first step being picked up.
        .Starting(RunStepName.Prepare));

        logger.LogInformation(
            "Run {RunId} started for {Repository} card {Card}",
            run.Id, run.Repository, run.CardNumber?.ToString() ?? "(draft)");

        _ = Task.Run(() => PrepareAsync(run.Id), _stopping.Token);

        return Task.FromResult(run);
    }

    public IReadOnlyList<Run> All() => runs.All();

    public Run? Find(string id) => runs.Find(id);

    public async Task<bool> DiscardAsync(string id, CancellationToken cancellationToken = default)
    {
        if (runs.Find(id) is null)
        {
            return false;
        }

        if (_workspaces.TryRemove(id, out var workspace))
        {
            try
            {
                await workspaces.ReleaseAsync(workspace, cancellationToken);
            }
            catch (Exception ex)
            {
                // Losing the folder is untidy; refusing to forget the run because of it would be
                // worse, because then the board keeps a row nobody can clear.
                logger.LogWarning(ex, "Could not release the working copy for run {RunId}", id);
            }
        }

        runs.Remove(id);

        return true;
    }

    /// <summary>
    /// The <c>prepare</c> step: a fresh copy of the repository, on a branch of its own.
    /// </summary>
    private async Task PrepareAsync(string runId)
    {
        try
        {
            var current = runs.Find(runId);

            if (current is null)
            {
                // Discarded while the step was queued. Nothing to prepare, nowhere to report to.
                return;
            }

            var workspace = await workspaces.CreateAsync(
                new WorkspaceRequest
                {
                    Repository = current.Repository,
                    CardNumber = current.CardNumber,
                    CardTitle = current.CardTitle,
                },
                _stopping.Token);

            _workspaces[runId] = workspace;

            runs.Update(runId, run => run
                .Succeeded(
                    RunStepName.Prepare,
                    $"Copied the repository and cut {workspace.Branch} from {workspace.BaseBranch} "
                    + $"at {workspace.BaseCommit[..7]}.")
                .Noting(
                    RunStepName.Understand,
                    "Nothing will move this yet: the agent runner is not built.")
                with
                {
                    Branch = workspace.Branch,
                    Directory = workspace.Directory,
                    BaseCommit = workspace.BaseCommit,
                });
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            runs.Update(runId, run => run
                .Failed(RunStepName.Prepare, "The application stopped before the copy finished.")
                .SkipAfter(RunStepName.Prepare));
        }
        catch (GitCommandException ex)
        {
            // Its Explanation, not its Message. The message is the command line and git's own
            // words; the explanation is the sentence written for whoever is looking at the board,
            // which is the only audience a failed step has.
            logger.LogWarning(ex, "Run {RunId} could not be prepared", runId);

            runs.Update(runId, run => run
                .Failed(RunStepName.Prepare, ex.Explanation)
                .SkipAfter(RunStepName.Prepare));
        }
        catch (WorkspaceException ex)
        {
            // This one is written as a sentence to begin with, because it is only ever raised for
            // a request that was wrong before anything was attempted.
            logger.LogWarning(ex, "Run {RunId} could not be prepared", runId);

            runs.Update(runId, run => run
                .Failed(RunStepName.Prepare, ex.Message)
                .SkipAfter(RunStepName.Prepare));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} could not be prepared", runId);

            runs.Update(runId, run => run
                .Failed(RunStepName.Prepare, $"Preparing the working copy failed: {ex.Message}")
                .SkipAfter(RunStepName.Prepare));
        }
    }

    public void Dispose()
    {
        _stopping.Cancel();
        _stopping.Dispose();
    }
}
