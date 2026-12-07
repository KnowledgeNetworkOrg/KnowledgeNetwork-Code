using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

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
    /// A pull request that cannot be read or closed stops the undo, so the run is kept and a Discard
    /// can try again. Each other failure is logged and the rest carries on: a run that cannot be
    /// cleared from the board is worse than a branch left behind.
    /// </remarks>
    internal async Task<UndoResult> UndoPublishedAsync(Run run, CancellationToken token)
    {
        UndoPullRequest? pullRequest = run.PullRequestNumber is null ? UndoPullRequest.None : null;

        if (run.PullRequestNumber is { } number)
        {
            PullRequestState? state = null;

            try
            {
                state = await pullRequests.StateAsync(run.Repository, number, token);
            }
            catch (GitHubCliException ex) when (PullRequestGone(ex))
            {
                logger.LogInformation(
                    "Pull request #{Number} for run {RunId} is no longer on GitHub, so nothing is open there.",
                    number, run.Id);
            }
            catch (Exception ex)
            {
                // Unread, a merged pull request cannot be told from an open one.
                logger.LogWarning(ex, "Could not read the state of pull request #{Number} for run {RunId}", number, run.Id);

                return new UndoResult { DealtWith = false };
            }

            if (state is PullRequestState.Merged)
            {
                logger.LogInformation(
                    "Run {RunId}'s pull request #{Number} was merged, so nothing it published is touched.",
                    run.Id, number);

                return new UndoResult { DealtWith = true, PullRequest = UndoPullRequest.Merged };
            }

            pullRequest = state is null ? UndoPullRequest.Gone : UndoPullRequest.Closed;

            if (state is PullRequestState.Open)
            {
                try
                {
                    await pullRequests.CloseAsync(run.Repository, number, token);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not close pull request #{Number} for run {RunId}", number, run.Id);

                    return new UndoResult { DealtWith = false };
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

                return new UndoResult { DealtWith = true, PullRequest = pullRequest };
            }

            try
            {
                // The card goes back on the board it is on, listed or not: the column to return to
                // is the one stored on the run, so no mapping is needed to undo a move.
                if (await board.ProjectOfAsync(itemId, token) is not { } projectId)
                {
                    logger.LogWarning(
                        "Could not move the card for run {RunId} back to {Status}: GitHub does not say which project it is on",
                        run.Id, status);
                }
                else if (!await board.MoveAsync(itemId, status, token, projectId))
                {
                    logger.LogWarning("Could not move the card for run {RunId} back to {Status}: the board has no such column", run.Id, status);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not move the card for run {RunId} back to {Status}", run.Id, status);
            }
        }

        return new UndoResult { DealtWith = true, PullRequest = pullRequest };
    }

    /// <summary>Whether a refusal is GitHub saying the pull request, or its repository, is not there.</summary>
    /// <remarks>
    /// Matched on gh's full phrases, never "could not resolve" alone: "Could not resolve host" is a
    /// network failure, and the run must be kept then. Checked by hand on 2026-10-18: a missing
    /// pull request answers "GraphQL: Could not resolve to a PullRequest with the number of 999999.
    /// (repository.pullRequest)", and a missing repository "GraphQL: Could not resolve to a
    /// Repository with the name 'KnowledgeNetworkOrg/no-such-repo-xyz'. (repository)". A private
    /// repository the token can no longer see answers the second too, so it counts as gone and the
    /// run is cleared; that is accepted.
    /// </remarks>
    internal static bool PullRequestGone(GitHubCliException ex) =>
        ex.Message.Contains("Could not resolve to a PullRequest", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("Could not resolve to a Repository", StringComparison.OrdinalIgnoreCase);
}
