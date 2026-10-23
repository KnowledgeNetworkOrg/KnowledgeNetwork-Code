using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>Logs what a loop decided, after an answer and after a step.</summary>
public sealed class LoopDecisionLog(ILogger<LoopDecisionLog> logger)
{
    internal void LogAfterAnswer(
        string runId,
        DecideAnswer answer,
        LoopDecision decision,
        bool forACheck = false,
        RunStepBlockPart? blockPart = null,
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

        switch (decision.Loop)
        {
            case RunStepOrigin.ReviewLoop when blockPart == RunStepBlockPart.Tests && answer == DecideAnswer.ContinueWithoutResolution:
                logger.LogInformation("Run {RunId} continued without resolution, without a passing check.", runId);
                break;

            case RunStepOrigin.ReviewLoop when blockPart == RunStepBlockPart.Tests && decision.Change?.Added is [{ Kind: RunStepKind.Check }]:
                logger.LogInformation("Run {RunId} checks again after a blocked check, with no fix.", runId);
                break;

            case RunStepOrigin.ReviewLoop when blockPart == RunStepBlockPart.Tests:
                logger.LogInformation("Run {RunId} carries on from the check decision with a Fix and a Check.", runId);
                break;

            case RunStepOrigin.ReviewLoop when answer == DecideAnswer.ContinueWithoutResolution:
                logger.LogInformation("Run {RunId} continued without resolution, with its review's open findings.", runId);
                break;

            case RunStepOrigin.ReviewLoop:
                logger.LogInformation("Run {RunId} carries on from the decision with a Fix and a Review.", runId);
                break;

            case RunStepOrigin.CheckLoop when answer == DecideAnswer.ContinueWithoutResolution:
                logger.LogInformation("Run {RunId} continued without resolution, without a passing check.", runId);
                break;

            case RunStepOrigin.CheckLoop when decision.Change?.Added is [{ Kind: RunStepKind.Check }]:
                logger.LogInformation("Run {RunId} checks again after a blocked check, with no fix.", runId);
                break;

            case RunStepOrigin.CheckLoop:
                logger.LogInformation("Run {RunId} carries on from the check decision with a Fix and a Check.", runId);
                break;

            case RunStepOrigin.LandLoop when forACheck && answer == DecideAnswer.ContinueWithoutResolution:
                logger.LogInformation("Run {RunId} continued without resolution, without a passing check.", runId);
                break;

            case RunStepOrigin.LandLoop when forACheck && decision.Change?.Added is [{ Kind: RunStepKind.Check }]:
                logger.LogInformation("Run {RunId} checks again after a blocked check, with no fix.", runId);
                break;

            case RunStepOrigin.LandLoop when forACheck:
                logger.LogInformation("Run {RunId} carries on from the check decision with a Fix and a Check.", runId);
                break;

            case RunStepOrigin.LandLoop when answer == DecideAnswer.ContinueWithoutResolution:
                logger.LogInformation("Run {RunId} continued without resolution, landing without the base merged in.", runId);
                break;

            case RunStepOrigin.LandLoop:
                logger.LogInformation("Run {RunId} resolves its conflict again from the decision.", runId);
                break;

            case RunStepOrigin.LockedFiles when answer is DecideAnswer.Allow or DecideAnswer.Drop:
                logger.LogInformation("Run {RunId} carries on with its change to locked files {Answer}.", runId, answer == DecideAnswer.Allow ? "allowed" : "dropped");
                break;

            case RunStepOrigin.ConflictJudge when answer == DecideAnswer.ContinueWithoutResolution:
                logger.LogInformation("Run {RunId} continued without resolution from the conflict judge's decision.", runId);
                break;

            case RunStepOrigin.ConflictJudge:
                logger.LogInformation("Run {RunId} carries on from the conflict judge's decision with feedback.", runId);
                break;
        }
    }

    internal void LogAfterStep(string runId, RunStep step, LoopDecision decision)
    {
        if (decision.Outcome == LoopOutcome.AskThePerson)
        {
            logger.LogInformation(
                "Run {RunId} decides at a Decide step after {Position}.", runId, decision.Change!.InsertAfterPosition);
        }
        else if (decision.Outcome == LoopOutcome.Again
            && (decision.Loop is RunStepOrigin.CheckLoop or RunStepOrigin.LandLoop)
            && step.Kind == RunStepKind.Check)
        {
            logger.LogInformation("Run {RunId} fixes what {Step} found and checks again.", runId, step.Name);
        }
        else if (decision.Outcome == LoopOutcome.Again
            && decision.Loop == RunStepOrigin.ReviewLoop
            && step.BlockPart is not null)
        {
            switch (decision.Change?.Added)
            {
                case [{ Kind: RunStepKind.Edit }, { Kind: RunStepKind.Check }]:
                    logger.LogInformation("Run {RunId} fixes what {Step} found and checks again.", runId, step.Name);
                    break;

                case [{ Kind: RunStepKind.Check }]:
                    logger.LogInformation("Run {RunId} checks again after {Step}.", runId, step.Name);
                    break;

                case [{ Kind: RunStepKind.Review, ReviewerRole: ReviewerRole.Second }]:
                    logger.LogInformation("Run {RunId} asks the second reviewer to sign off after {Step}.", runId, step.Name);
                    break;

                case [{ Kind: RunStepKind.Review }]:
                    logger.LogInformation("Run {RunId} reviews again after {Step}, to read the fixes the tests asked for.", runId, step.Name);
                    break;

                case [{ Kind: RunStepKind.Review }, { Kind: RunStepKind.Review }]:
                    logger.LogInformation("Run {RunId} reviews again with both reviewers after {Step}, to read the fixes the tests asked for.", runId, step.Name);
                    break;

                case [{ Kind: RunStepKind.Edit }, { Kind: RunStepKind.Review }, { Kind: RunStepKind.Review }]:
                    logger.LogInformation("Run {RunId} adds a Fix and a review by both reviewers after {Step}.", runId, step.Name);
                    break;

                default:
                    logger.LogInformation("Run {RunId} adds a Fix and another review after {Step}.", runId, step.Name);
                    break;
            }
        }
        else if (decision.Outcome == LoopOutcome.Again)
        {
            logger.LogInformation("Run {RunId} adds a Fix and another review after {Step}.", runId, step.Name);
        }
    }
}
