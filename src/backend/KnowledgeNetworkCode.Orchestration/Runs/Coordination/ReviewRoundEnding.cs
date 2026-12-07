using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// Seals a round's two reviewers in list order, and records what the round left besides their
/// words in one commit of its own.
/// </summary>
/// <remarks>
/// Nothing here writes a move, a cost row or a finding: the walk records both endings and the
/// round's decision in one store write after this has returned (ADR-013 §5).
/// </remarks>
public sealed class ReviewRoundEnding(IAgentStepRunner steps)
{
    /// <summary>The results of the reviewers read, by position, after each draft is sealed.</summary>
    internal async Task<IReadOnlyDictionary<int, AgentStepResult>> SealAsync(
        Run run,
        IReadOnlyList<(int Position, ReviewRead Read)> reads,
        TaskBrief brief,
        CancellationToken stopping)
    {
        var results = new Dictionary<int, AgentStepResult>();
        var recordRun = run;

        foreach (var (position, read) in reads.OrderBy(entry => entry.Position))
        {
            var result = read.Draft is { } draft
                ? await steps.SealReviewAsync(draft, recordRun, brief, stopping)
                : read.EndedBeforeRunning
                    ?? throw new InvalidOperationException($"The reviewer at position {position} has neither a draft nor an ending.");

            results[position] = result;
            recordRun = Recorded(recordRun, position, result);
        }

        return results;
    }

    /// <summary>Commits what the round left besides the two words files, after both have ended.</summary>
    internal Task<RoundLeftovers?> CommitStrayAsync(
        Run run,
        int position,
        RunStep step,
        string stepBase,
        string directory,
        TaskBrief brief,
        string description,
        CancellationToken stopping) =>
        steps.CommitRoundApartAsync(run, position, step, stepBase, directory, brief, description, stopping);

    /// <summary>
    /// The run with a reviewer's ending applied, without numbering its findings again: the seal
    /// numbered them once, and the file and the store must name each finding the same.
    /// </summary>
    /// <param name="keepDetail">
    /// True where a move has already written the step's sentence, such as the pair's one write, so
    /// the sleep clause and any decision sentence the move added are not replaced.
    /// </param>
    internal static Run Recorded(Run run, int position, AgentStepResult result, bool keepDetail = false) =>
        run.WithStep(position, step => step with
        {
            State = result.EndingState
                ?? (result.Succeeded ? RunStepState.Succeeded
                    : result.Outcome == AgentOutcome.OutOfAllowance ? RunStepState.Interrupted
                    : RunStepState.Failed),
            Detail = keepDetail ? step.Detail : result.Detail,
            Commit = result.Commit ?? step.Commit,
            SessionId = result.SessionId ?? step.SessionId,
            RanWith = result.RanWith ?? step.RanWith,
            CheckVerdict = result.CheckVerdict ?? step.CheckVerdict,
            FilesCommittedApart = result.FilesCommittedApart,
            ReviewVerdict = result.Verdict ?? step.ReviewVerdict,
            Flag = result.Flag ?? step.Flag,
            Findings = result.Findings ?? step.Findings,
        });

    /// <summary>A reviewer that already succeeded, read back as the result the round is judged with.</summary>
    internal static AgentStepResult Stored(RunStep step) =>
        new()
        {
            Succeeded = step.State == RunStepState.Succeeded,
            Detail = step.Detail ?? "",
            Commit = step.Commit,
            SessionId = step.SessionId,
            RanWith = step.RanWith,
            Outcome = AgentOutcome.Succeeded,
            EndingState = step.State,
            Verdict = step.ReviewVerdict,
            Findings = step.Findings,
            Flag = step.Flag,
            FilesCommittedApart = step.FilesCommittedApart,
        };
}
