using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// The locked files still unanswered, and why they could not be read when they could not.
/// </summary>
/// <param name="Files">Each held file's fact, with whether an earlier Allow no longer applies.</param>
/// <param name="Unreadable">
/// The sentence saying why the files could not be read, null when they were. The walk logs it and
/// asks at the next moment; Land stops on it, because it publishes next (ADR-010).
/// </param>
public sealed record HeldFilesRead(IReadOnlyList<HeldFileFact> Files, string? Unreadable);

/// <summary>One end of a round, as the caller that ended it names it.</summary>
public sealed record RoundEnd
{
    public required int FollowedPosition { get; init; }

    /// <summary>The run as the round's write left it, for its judge and its locked-files read.</summary>
    public required Run Ended { get; init; }

    public required LoopDecision Decision { get; init; }

    public required JudgeRound? Round { get; init; }

    public required bool EndsARound { get; init; }

    public required bool JudgeRuns { get; init; }

    /// <summary>The files the caller already read, or null to read them here.</summary>
    public required IReadOnlyList<HeldFileFact>? Held { get; init; }
}

/// <summary>
/// The one end of a round: the judge's session, the locked files still unanswered, one pause, the
/// pull request brought up to date, and the decision reached.
/// </summary>
public sealed class RoundEnding(
    IRunStore runs,
    JudgeAsking judge,
    JudgePauses judgePauses,
    DraftPullRequestUpkeep draftPullRequests,
    ILockedFilesGuard lockedFiles,
    LiveAttempts live,
    TimeProvider time,
    ILogger<RoundEnding> logger)
{
    /// <summary>
    /// The locked files still unanswered, with whether an earlier Allow no longer applies. Reading
    /// a file's allowed version can still list the file, but any failure that leaves the files
    /// unknown is said once, so each caller chooses what to do with it.
    /// </summary>
    internal async Task<HeldFilesRead> HeldFilesAsync(
        Run run, string card, LiveAttempt attempt, CancellationToken stopping)
    {
        if (run.Directory is not { Length: > 0 } directory)
        {
            return new HeldFilesRead([], null);
        }

        IReadOnlyList<string> files;

        try
        {
            files = await lockedFiles.UnallowedAsync(directory, run, card, attempt.Token);
        }
        catch (Exception ex)
        {
            RethrowIfCancelled(ex, attempt, stopping);

            if (ex is GitCommandException git)
            {
                return new HeldFilesRead([], git.Explanation);
            }

            logger.LogWarning(ex, "Run {RunId} could not gather its locked files", run.Id);

            return new HeldFilesRead([], ex.Message);
        }

        var held = new List<HeldFileFact>();
        string? unreadable = null;

        foreach (var file in files)
        {
            try
            {
                var allowed = await lockedFiles.AllowedVersionAsync(directory, run, file, attempt.Token);

                held.Add(new HeldFileFact(file, allowed.EarlierAllowNoLongerApplies));
            }
            catch (Exception ex)
            {
                RethrowIfCancelled(ex, attempt, stopping);

                logger.LogWarning(ex, "Run {RunId} could not read the allowed version of {Path}", run.Id, file);

                held.Add(new HeldFileFact(file, false));

                if (ex is not GitCommandException)
                {
                    unreadable = ex.Message;
                }
            }
        }

        return new HeldFilesRead(held, unreadable);
    }

    /// <summary>
    /// Runs the five steps an ending round takes, returning true when the run now waits at a pause.
    /// </summary>
    internal async Task<bool> EndAsync(
        string runId,
        RoundEnd end,
        LiveAttempt attempt,
        string card,
        CancellationToken stopping)
    {
        if (end.EndsARound)
        {
            IReadOnlyList<JudgeQuestion> asked = [];

            if (end.JudgeRuns && end.Ended.Judge is not null)
            {
                asked = await judge.AskAsync(
                    runId, JudgeMoment.AfterRound, end.FollowedPosition, end.Round, attempt.Token);
            }

            var held = end.Held ?? [];

            if (end.Held is null)
            {
                var read = await HeldFilesAsync(end.Ended, card, attempt, stopping);

                if (read.Unreadable is { } unreadable)
                {
                    logger.LogWarning(
                        "Run {RunId} could not read its locked files for a pause: {Reason}", runId, unreadable);
                }
                else
                {
                    held = read.Files;
                }
            }

            if (runs.Find(runId) is not { } current)
            {
                return false;
            }

            if (judgePauses.AfterRound(
                runId, current, end.FollowedPosition, end.Decision, asked, held) is { } pause)
            {
                await ReachAsync(runId, pause, stopping, card);

                return true;
            }
        }

        if (end.Decision.Change is { AddsADecision: true } change)
        {
            runs.Update(runId, current => current.Waiting(change.InsertAfterPosition + 1, time.GetUtcNow()));
        }

        return false;
    }

    /// <summary>Updates the pull request for a pause, then marks its decision reached.</summary>
    internal async Task ReachAsync(string runId, JudgePause pause, CancellationToken stopping, string card)
    {
        await draftPullRequests.KeepPullRequestCurrentAsync(runId, pause.Position, stopping, card);

        runs.Update(runId, current => current.Waiting(pause.Position, time.GetUtcNow()));
    }

    private void RethrowIfCancelled(Exception ex, LiveAttempt attempt, CancellationToken stopping)
    {
        if (live.PersonCancelled(attempt.Token, stopping) || stopping.IsCancellationRequested)
        {
            throw new OperationCanceledException(ex.Message, ex, attempt.Token);
        }
    }
}
