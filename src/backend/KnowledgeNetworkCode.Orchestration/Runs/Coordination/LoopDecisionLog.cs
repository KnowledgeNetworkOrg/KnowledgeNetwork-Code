using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>Logs what a loop decided, after an answer and after a step.</summary>
public sealed class LoopDecisionLog(ILogger<LoopDecisionLog> logger)
{
    public void LogAfterAnswer(
        string runId,
        LoopDecision decision,
        IReadOnlyList<HeldFileAnswer>? heldFiles = null)
    {
        foreach (var file in heldFiles ?? [])
        {
            logger.LogInformation(
                "Run {RunId} carries on with its change to locked file {File} {Answer}.",
                runId,
                file.File,
                file.Answer == DecideAnswer.Allow ? "allowed" : "dropped");
        }

        switch (decision.Kind)
        {
            case LoopDecisionKind.EndedWithoutAPassingCheck:
                logger.LogInformation("Run {RunId} continued without resolution, without a passing check.", runId);
                break;

            case LoopDecisionKind.CheckAgainAfterBlocked:
                logger.LogInformation("Run {RunId} checks again after a blocked check, with no fix.", runId);
                break;

            case LoopDecisionKind.FixAndCheckFromTheDecision:
                logger.LogInformation("Run {RunId} carries on from the check decision with a Fix and a Check.", runId);
                break;

            case LoopDecisionKind.EndedWithOpenFindings:
                logger.LogInformation("Run {RunId} continued without resolution, with its review's open findings.", runId);
                break;

            case LoopDecisionKind.FixAndReviewFromTheDecision:
                logger.LogInformation("Run {RunId} carries on from the decision with a Fix and a Review.", runId);
                break;

            case LoopDecisionKind.FixAndBothReviewersFromTheDecision:
                logger.LogInformation("Run {RunId} carries on from the decision with a Fix and a review by both reviewers.", runId);
                break;

            case LoopDecisionKind.LandedWithoutTheBase:
                logger.LogInformation("Run {RunId} continued without resolution, landing without the base merged in.", runId);
                break;

            case LoopDecisionKind.ResolveAgain:
                logger.LogInformation("Run {RunId} resolves its conflict again from the decision.", runId);
                break;

            case LoopDecisionKind.JudgeContinuedWithoutResolution:
                logger.LogInformation("Run {RunId} continued without resolution from the conflict judge's decision.", runId);
                break;

            case LoopDecisionKind.JudgeFeedback:
                logger.LogInformation("Run {RunId} carries on from the conflict judge's decision with feedback.", runId);
                break;

            case LoopDecisionKind.LandReviewEnded:
                logger.LogInformation(
                    "Run {RunId} continued without resolution at the Land loop's review decision.", runId);
                break;

            case LoopDecisionKind.LandReviewFixAndCheckFromTheDecision:
                logger.LogInformation(
                    "Run {RunId} carries on from the Land loop's review decision with a Fix and a Check.", runId);
                break;
        }
    }

    public void LogAfterStep(string runId, RunStep step, LoopDecision decision)
    {
        switch (decision.Kind)
        {
            case LoopDecisionKind.AsksThePerson:
                logger.LogInformation(
                    "Run {RunId} decides at a Decide step after {Position}.",
                    runId,
                    decision.Change!.InsertAfterPosition);
                break;

            case LoopDecisionKind.FixAndCheckAgain:
                logger.LogInformation("Run {RunId} fixes what {Step} found and checks again.", runId, step.Name);
                break;

            case LoopDecisionKind.CheckAgain:
                logger.LogInformation("Run {RunId} checks again after {Step}.", runId, step.Name);
                break;

            case LoopDecisionKind.SecondReviewerSignsOff:
                logger.LogInformation("Run {RunId} asks the second reviewer to sign off after {Step}.", runId, step.Name);
                break;

            case LoopDecisionKind.ReviewAgain:
                logger.LogInformation("Run {RunId} reviews again after {Step}, to read the fixes the tests asked for.", runId, step.Name);
                break;

            case LoopDecisionKind.BothReviewersAgain:
                logger.LogInformation("Run {RunId} reviews again with both reviewers after {Step}, to read the fixes the tests asked for.", runId, step.Name);
                break;

            case LoopDecisionKind.FixAndBothReviewers:
                logger.LogInformation("Run {RunId} adds a Fix and a review by both reviewers after {Step}.", runId, step.Name);
                break;

            case LoopDecisionKind.FixAndReviewAgain:
                logger.LogInformation("Run {RunId} adds a Fix and another review after {Step}.", runId, step.Name);
                break;

            case LoopDecisionKind.LandReviewsAdded:
                logger.LogInformation(
                    "Run {RunId} adds the Land loop's two reviewers before Land after {Step}.", runId, step.Name);
                break;

            case LoopDecisionKind.LandReviewFixAndCheck:
                logger.LogInformation(
                    "Run {RunId} adds a Fix and a Check after the Land loop's review at {Step}.", runId, step.Name);
                break;
        }
    }
}
