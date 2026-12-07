using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// Every call the coordinator makes to the conflict judge. Never throws: nothing about the judge
/// may fail a run (ADR-014 §6), so a session that throws is logged here and asks nothing.
/// </summary>
public sealed class JudgeAsking(IConflictJudge judge, ILogger<JudgeAsking> logger)
{
    internal async Task<IReadOnlyList<JudgeQuestion>> AskAsync(
        string runId,
        JudgeMoment moment,
        int followedPosition,
        JudgeRound? round,
        CancellationToken token)
    {
        try
        {
            return await judge.RunAsync(runId, moment, followedPosition, round, token);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not run its conflict judge at {Moment}", runId, moment);

            return [];
        }
    }

    internal void RemoveLeftoverFolders()
    {
        try
        {
            judge.RemoveLeftoverFolders();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The conflict judge's leftover folders could not be removed");
        }
    }

    internal async Task<AnswerReading> ReadAnswerAsync(
        string runId,
        int decisionPosition,
        CancellationToken token)
    {
        try
        {
            return await judge.ReadAnswerAsync(runId, decisionPosition, token);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not read the answer at position {Position}", runId, decisionPosition);

            return AnswerReading.NotRead;
        }
    }
}
