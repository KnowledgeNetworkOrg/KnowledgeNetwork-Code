using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// Where a run's working copy stands: the commit a step starts from, and the commit landing left it
/// at.
/// </summary>
public sealed class StepCommitPoints(IStepCommits commits, ILogger<StepCommitPoints> logger)
{
    /// <summary>
    /// The commit the run's working copy stands at, recorded as a step's starting point when it
    /// starts (<c>STEP_MOVES_SPEC.md</c> §3), or null when it cannot be read.
    /// </summary>
    /// <remarks>
    /// Never throws: a failed read must not fail a step it would not have failed before, and a
    /// cancel or a shutdown during it is met by the caller, which then never starts the step.
    /// </remarks>
    internal async Task<string?> StartingPointAsync(Run run, LiveAttempt attempt)
    {
        if (run.Directory is not { Length: > 0 } directory)
        {
            logger.LogWarning("Run {RunId} has no working copy to read a starting point from", run.Id);

            return null;
        }

        try
        {
            return await commits.HeadAsync(directory, attempt.Token);
        }
        catch (Exception) when (attempt.Token.IsCancellationRequested)
        {
            // A cancel or the tool stopping, which the caller meets next; no fault in the copy.
            return null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not read its working copy's commit to start from", run.Id);

            return null;
        }
    }

    /// <summary>
    /// The commit the working copy stands at once landing has published, recorded on Land's
    /// ending (<c>STEP_MOVES_SPEC.md</c> §3), or null when it cannot be read.
    /// </summary>
    /// <remarks>
    /// Asked of the working copy rather than taken from anything landing returned, because landing
    /// itself does not always push — a run that changed nothing does not, and by the time it does
    /// the branch is usually already at this commit from the last step's own push.
    /// <para>
    /// Never throws, and never cut short by the tool stopping: the work is already public, and a
    /// read that failed now would leave Land running with its pull request unrecorded.
    /// </para>
    /// </remarks>
    internal async Task<string?> LandedAtAsync(Run run)
    {
        if (run.Directory is not { Length: > 0 } directory)
        {
            return null;
        }

        try
        {
            return await commits.HeadAsync(directory, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not read the commit it landed at", run.Id);

            return null;
        }
    }
}
