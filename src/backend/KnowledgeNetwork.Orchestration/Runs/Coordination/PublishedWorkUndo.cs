using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>Undoes what a discarded run published.</summary>
public sealed class PublishedWorkUndo(
    IRunStore runs,
    IPullRequestClient pullRequests,
    IBranchClient branches,
    IBoardStatusWriter board,
    ILogger<PublishedWorkUndo> logger)
{
    /// <summary>
    /// Closes an ended run's open pull request, deletes its branch, and puts its card back where it
    /// started — unless the pull request was merged, which leaves all of it alone.
    /// </summary>
    /// <remarks>
    /// Each failure is logged and the rest carries on: a run that cannot be cleared from the board
    /// is worse than a branch left behind.
    /// </remarks>
    internal async Task UndoPublishedAsync(Run run, CancellationToken token)
    {
        if (run.PullRequestNumber is { } number)
        {
            PullRequestState state;

            try
            {
                state = await pullRequests.StateAsync(run.Repository, number, token);
            }
            catch (Exception ex)
            {
                // Unread, a merged pull request cannot be told from an open one.
                logger.LogWarning(ex, "Could not read the state of pull request #{Number} for run {RunId}", number, run.Id);

                return;
            }

            if (state is PullRequestState.Merged)
            {
                logger.LogInformation(
                    "Run {RunId}'s pull request #{Number} was merged, so nothing it published is touched.",
                    run.Id, number);

                return;
            }

            if (state is PullRequestState.Open)
            {
                try
                {
                    await pullRequests.CloseAsync(run.Repository, number, token);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not close pull request #{Number} for run {RunId}", number, run.Id);
                }
            }
        }

        if (run.Branch is { Length: > 0 } branch)
        {
            try
            {
                await branches.DeleteAsync(run.Repository, branch, token);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not delete branch {Branch} for run {RunId}", branch, run.Id);
            }
        }

        if (run is { ItemId: { Length: > 0 } itemId, StartedFromStatus: { Length: > 0 } status })
        {
            // Another run of the card is under way, and the card is where that one put it. Only one
            // under way counts: an ended one may never move the card, and two ended runs discarded
            // at once both move it to the same inherited column.
            if (runs.All().Any(other => other.Id != run.Id && other.ItemId == itemId && !other.State.IsEnded()))
            {
                logger.LogInformation(
                    "Run {RunId}'s card is left where it is: another run of it is under way.", run.Id);

                return;
            }

            try
            {
                if (!await board.MoveAsync(itemId, status, token))
                {
                    logger.LogWarning("Could not move the card for run {RunId} back to {Status}: the board has no such column", run.Id, status);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not move the card for run {RunId} back to {Status}", run.Id, status);
            }
        }
    }
}
