using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>
/// Starts runs and moves them along their five steps.
/// </summary>
/// <remarks>
/// <b>All five now do something.</b> Prepare cuts a working copy; understand, change and check
/// are performed by an agent inside it, each ending in a commit; land pushes the branch and opens
/// the pull request. The first and last are deterministic git and GitHub calls and the middle
/// three are the agent, which is the trust boundary this project is built on — and because the
/// split falls exactly on step edges, a run's picture can show who did each part.
/// <para>
/// Moving the card on the GitHub board as a run progresses is the one thing still missing, and is
/// its own card. Landing says what it did either way.
/// </para>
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
    ITaskBriefBuilder briefs,
    IAgentStepRunner steps,
    ILandingStep landing,
    ILogger<RunCoordinator> logger) : IRunCoordinator, IDisposable
{
    /// <summary>The three steps an agent performs, in the order they happen.</summary>
    private static readonly RunStepName[] AgentSteps =
        [RunStepName.Understand, RunStepName.Change, RunStepName.Check];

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

        _ = Task.Run(() => WorkAsync(run.Id), _stopping.Token);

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
    /// The whole run: a working copy, the three steps the agent performs inside it, then landing.
    /// </summary>
    /// <remarks>
    /// One background task rather than five, because the steps are strictly sequential — each one
    /// is handed what the last one produced — and because a run that is abandoned halfway needs
    /// exactly one thing to stop.
    /// </remarks>
    private async Task WorkAsync(string runId)
    {
        if (!await PrepareAsync(runId))
        {
            return;
        }

        var prepared = runs.Find(runId);

        if (prepared is null)
        {
            return;
        }

        TaskBrief brief;

        try
        {
            brief = await briefs.BuildAsync(prepared, _stopping.Token);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} could not read its card", runId);

            Stop(runId, RunStepName.Understand, $"The card could not be read: {ex.Message}");

            return;
        }

        // What one step hands the next: the plan, then the summary of what changed. Deliberately
        // just the agent's own closing words — the substance travels in the commit, which the
        // next step can see simply by standing in the working copy.
        var handover = "";

        foreach (var step in AgentSteps)
        {
            runs.Update(runId, run => run.Starting(step));

            var current = runs.Find(runId);

            if (current is null)
            {
                // Discarded mid-run. There is nothing left to report into.
                return;
            }

            AgentStepResult result;

            try
            {
                result = await steps.RunAsync(current, step, brief, handover, _stopping.Token);
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                Stop(runId, step, "The application stopped before the step finished.");

                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Run {RunId} failed during {Step}", runId, step);

                Stop(runId, step, $"The {Name(step)} step could not be run: {ex.Message}");

                return;
            }

            if (!result.Succeeded)
            {
                logger.LogInformation("Run {RunId} stopped at {Step}: {Detail}", runId, step, result.Detail);

                Stop(runId, step, result.Detail);

                return;
            }

            runs.Update(runId, run => run.Succeeded(step, result.Detail));

            handover = result.Message;
        }

        await LandAsync(runId);
    }

    /// <summary>
    /// The <c>land</c> step: pushes the branch and opens the pull request.
    /// </summary>
    /// <remarks>
    /// Reached only when every step before it succeeded, because a failure returns out of the run
    /// before this. Landing checks that for itself as well — it is the one step that makes work
    /// public, so it does not take its caller's word for whether it should.
    /// </remarks>
    private async Task LandAsync(string runId)
    {
        runs.Update(runId, run => run.Starting(RunStepName.Land));

        var finished = runs.Find(runId);

        if (finished is null)
        {
            // Discarded while the agent steps were running. Nothing left to publish or report to.
            return;
        }

        LandingResult result;

        try
        {
            result = await landing.RunAsync(finished, _stopping.Token);
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            Stop(runId, RunStepName.Land, "The application stopped before the work could be published.");

            return;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} failed while landing", runId);

            Stop(runId, RunStepName.Land, $"The work could not be published: {ex.Message}");

            return;
        }

        if (!result.Succeeded)
        {
            logger.LogInformation("Run {RunId} could not land: {Detail}", runId, result.Detail);

            Stop(runId, RunStepName.Land, result.Detail);

            return;
        }

        runs.Update(runId, run => (run with
        {
            PullRequestNumber = result.PullRequestNumber,
            PullRequestUrl = result.PullRequestUrl,
        })
        .Succeeded(RunStepName.Land, result.Detail));

        logger.LogInformation(
            "Run {RunId} finished. {Detail}", runId, result.Detail);
    }

    /// <summary>
    /// The <c>prepare</c> step: a fresh copy of the repository, on a branch of its own.
    /// </summary>
    /// <returns>Whether the run should carry on.</returns>
    private async Task<bool> PrepareAsync(string runId)
    {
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
                _stopping.Token);

            _workspaces[runId] = workspace;

            runs.Update(runId, run => run
                .Succeeded(
                    RunStepName.Prepare,
                    $"Copied the repository and cut {workspace.Branch} from {workspace.BaseBranch} "
                    + $"at {workspace.BaseCommit[..7]}.")
                with
                {
                    Branch = workspace.Branch,
                    Directory = workspace.Directory,
                    BaseBranch = workspace.BaseBranch,
                    BaseCommit = workspace.BaseCommit,
                });

            return true;
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            Stop(runId, RunStepName.Prepare, "The application stopped before the copy finished.");
        }
        catch (GitCommandException ex)
        {
            // Its Explanation, not its Message. The message is the command line and git's own
            // words; the explanation is the sentence written for whoever is looking at the board,
            // which is the only audience a failed step has.
            logger.LogWarning(ex, "Run {RunId} could not be prepared", runId);

            Stop(runId, RunStepName.Prepare, ex.Explanation);
        }
        catch (WorkspaceException ex)
        {
            // This one is written as a sentence to begin with, because it is only ever raised for
            // a request that was wrong before anything was attempted.
            logger.LogWarning(ex, "Run {RunId} could not be prepared", runId);

            Stop(runId, RunStepName.Prepare, ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} could not be prepared", runId);

            Stop(runId, RunStepName.Prepare, $"Preparing the working copy failed: {ex.Message}");
        }

        return false;
    }

    /// <summary>
    /// Ends a run at a failed step, and marks everything after it as never going to happen.
    /// </summary>
    /// <remarks>
    /// "Skipped" and "waiting" look different on the board on purpose: a run that failed at step
    /// two should not leave three steps looking like they are still coming.
    /// </remarks>
    private void Stop(string runId, RunStepName step, string detail) =>
        runs.Update(runId, run => run.Failed(step, detail).SkipAfter(step));

    private static string Name(RunStepName step) => step.ToString().ToLowerInvariant();

    public void Dispose()
    {
        _stopping.Cancel();
        _stopping.Dispose();
    }
}
