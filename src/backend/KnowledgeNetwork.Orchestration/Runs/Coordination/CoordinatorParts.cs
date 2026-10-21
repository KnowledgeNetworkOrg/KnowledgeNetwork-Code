using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.PullRequestText;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Runs.Coordination;

/// <summary>
/// Makes the coordinator's parts, in the order each needs the ones before it.
/// </summary>
/// <remarks>
/// A field initialiser on the coordinator cannot name another field (CS0236), so a part that needs
/// another part could not be made there. This class has an ordinary constructor, and the
/// coordinator makes it in one field initialiser that names only its own parameters.
/// </remarks>
public sealed class CoordinatorParts
{
    public CoordinatorParts(
        IRunStore runs,
        IWorkspaceProvider workspaces,
        ITaskBriefBuilder briefs,
        IAgentStepRunner steps,
        ILandingStep landing,
        IBaseMerge baseMerge,
        IPullRequestClient pullRequests,
        IBranchClient branches,
        IStepCommits commits,
        PullRequestWords pullRequestWords,
        IRunStatusReporter reporter,
        IBoardStatusWriter board,
        IRunEventHub events,
        IMachinePower power,
        IOptionsMonitor<RunOptions> runOptions,
        TimeProvider time,
        ILoggerFactory loggerFactory,
        IConflictJudge? judge = null,
        IJudgeSessions? judgeSessions = null,
        ILockedFilesGuard? lockedFiles = null)
    {
        DraftPullRequests = new(
            runs, briefs, commits, pullRequests, pullRequestWords, loggerFactory.CreateLogger<DraftPullRequestUpkeep>());

        StepMoves = new(runs, events, loggerFactory.CreateLogger<StepMoveRecording>());

        SilenceLoop = new(runs, events, power, time, loggerFactory.CreateLogger<SilenceWatchLoop>());

        Sweep = new(runs, workspaces, loggerFactory.CreateLogger<UnownedFolderSweep>());

        PublishedWork = new(
            runs, pullRequests, branches, board, loggerFactory.CreateLogger<PublishedWorkUndo>());

        RetryCommits = new(commits, baseMerge);

        LoopLog = new(loggerFactory.CreateLogger<LoopDecisionLog>());

        Live = new(runs, time);

        Queueing = new(runs, runOptions, time, loggerFactory.CreateLogger<RunQueueing>());

        Stopping = new(
            runs, StepMoves, DraftPullRequests, reporter, events, Live, time, judge,
            loggerFactory.CreateLogger<StepStopping>());

        CommitPoints = new(commits, loggerFactory.CreateLogger<StepCommitPoints>());

        JudgePauses = judgeSessions is null ? null : new(runs, judgeSessions);

        Workspaces = new(
            runs, workspaces, StepMoves, Stopping, runOptions, time, loggerFactory.CreateLogger<RunWorkspaces>());

        Landing = new(
            landing,
            baseMerge,
            runs,
            StepMoves,
            DraftPullRequests,
            reporter,
            events,
            Live,
            Stopping,
            CommitPoints,
            time,
            judge,
            loggerFactory.CreateLogger<RunLanding>(),
            lockedFiles,
            JudgePauses);

        Walking = new(
            runs,
            briefs,
            steps,
            SilenceLoop,
            LoopLog,
            StepMoves,
            DraftPullRequests,
            reporter,
            events,
            Live,
            power,
            runOptions,
            time,
            Stopping,
            Workspaces,
            Landing,
            CommitPoints,
            judge,
            loggerFactory.CreateLogger<RunWalking>(),
            JudgePauses);

        Cancelling = new(
            runs,
            steps,
            StepMoves,
            DraftPullRequests,
            events,
            Live,
            runOptions,
            time,
            loggerFactory.CreateLogger<RunCancelling>());

        Restart = new(
            runs, StepMoves, events, Sweep, runOptions, time, judge, judgeSessions,
            loggerFactory.CreateLogger<RestartVisit>());
    }

    internal DraftPullRequestUpkeep DraftPullRequests { get; }

    internal StepMoveRecording StepMoves { get; }

    internal SilenceWatchLoop SilenceLoop { get; }

    internal UnownedFolderSweep Sweep { get; }

    internal PublishedWorkUndo PublishedWork { get; }

    internal RetryCommits RetryCommits { get; }

    internal LoopDecisionLog LoopLog { get; }

    internal LiveAttempts Live { get; }

    internal RunQueueing Queueing { get; }

    internal StepStopping Stopping { get; }

    internal StepCommitPoints CommitPoints { get; }

    internal JudgePauses? JudgePauses { get; }

    internal RunWorkspaces Workspaces { get; }

    internal RunLanding Landing { get; }

    internal RunWalking Walking { get; }

    internal RunCancelling Cancelling { get; }

    internal RestartVisit Restart { get; }
}
