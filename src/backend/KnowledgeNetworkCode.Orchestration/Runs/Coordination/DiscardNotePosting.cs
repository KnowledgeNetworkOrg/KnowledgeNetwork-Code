using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>Writes the one line a discard leaves on the card's issue.</summary>
/// <remarks>
/// A write GitHub refuses, or one cut short by the tool stopping, is logged and never stops the
/// discard: the row is about to go, and a card without the line is better than a run nobody can
/// clear.
/// </remarks>
public sealed class DiscardNotePosting(
    IPullRequestClient pullRequests,
    TimeProvider time,
    ILogger<DiscardNotePosting> logger)
{
    internal async Task PostAsync(Run run, CancellationToken cancellationToken)
    {
        if (run.CardNumber is not { } card)
        {
            logger.LogInformation("Run {RunId} has no card, so a discard leaves no line for it", run.Id);

            return;
        }

        try
        {
            await pullRequests.PostCommentAsync(
                run.Repository, card, DiscardedRunNote.Words(run, time.GetUtcNow()), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("Run {RunId} stopped while writing its discard line", run.Id);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex, "Run {RunId} could not write its discard line on card #{Card}", run.Id, card);
        }
    }
}
