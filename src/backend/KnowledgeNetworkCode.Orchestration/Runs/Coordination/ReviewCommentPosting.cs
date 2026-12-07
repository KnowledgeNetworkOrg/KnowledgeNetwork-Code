using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// Posts the one comment that carries a finished run's reviews to its pull request.
/// </summary>
/// <remarks>
/// Land calls it once, after publishing. An attempt is written down before the first post, so a
/// restart, a Retry or a refusal never posts twice; a failed post is recorded and never tried
/// again, and never fails the run (ADR-013 §9).
/// </remarks>
public sealed class ReviewCommentPosting(
    IRunStore runs,
    IPullRequestClient pullRequests,
    ReviewCommentWords words,
    ILogger<ReviewCommentPosting> logger)
{
    internal async Task PostAsync(string runId, Run run, CancellationToken cancellationToken)
    {
        if (run.PullRequestNumber is not { } number
            || run.ReviewComment is not null
            || !LoopRules.IsBlockRun(run))
        {
            return;
        }

        string? first = null;

        try
        {
            var parts = await words.PartsAsync(run, cancellationToken);

            if (parts.Count == 0)
            {
                return;
            }

            if (!Recording(runId, ReviewComment.AboutToPost))
            {
                return;
            }

            foreach (var part in parts)
            {
                var url = await pullRequests.PostCommentAsync(run.Repository, number, part, cancellationToken);

                first ??= url;
            }

            Recording(runId, ReviewComment.Posted(first ?? ""));

            logger.LogInformation(
                "Run {RunId} posted its reviews on pull request #{Number}", runId, number);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The tool is stopping. "About to post" stays as it is, so a restart does not post a
            // second comment that may already be partly there.
            logger.LogInformation("Run {RunId} stopped while posting its reviews", runId);
        }
        catch (Exception ex)
        {
            // Land has already published, so a comment GitHub refused is recorded, not raised.
            logger.LogWarning(ex, "Run {RunId} could not post its reviews on pull request #{Number}", runId, number);

            Recording(runId, ReviewComment.Failed($"The reviews could not be posted: {ex.Message}"));
        }
    }

    private bool Recording(string runId, ReviewComment comment)
    {
        try
        {
            return runs.Update(runId, current => current with { ReviewComment = comment }) is not null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not record its review comment", runId);

            return false;
        }
    }
}
