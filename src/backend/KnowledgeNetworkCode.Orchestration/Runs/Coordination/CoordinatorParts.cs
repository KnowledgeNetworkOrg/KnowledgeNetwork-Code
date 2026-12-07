using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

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
        StepSeal seal,
        PullRequestWords pullRequestWords,
        IRunStatusReporter reporter,
        IBoardStatusWriter board,
        IRunEventHub events,
        IMachinePower power,
        IOptionsMonitor<RunOptions> runOptions,
        TimeProvider time,
        ILoggerFactory loggerFactory,
        IConflictJudge judge,
        IJudgeSessions judgeSessions,
        ILockedFilesGuard lockedFiles)
    {
        ArgumentNullException.ThrowIfNull(judge);
        ArgumentNullException.ThrowIfNull(judgeSessions);
        ArgumentNullException.ThrowIfNull(lockedFiles);

        var judgeAsking = new JudgeAsking(judge, loggerFactory.CreateLogger<JudgeAsking>());

        DraftPullRequests = new(
            runs, briefs, commits, pullRequests, pullRequestWords, loggerFactory.CreateLogger<DraftPullRequestUpkeep>());

        ReviewComment = new(
            runs,
            pullRequests,
            new ReviewCommentWords(commits, new JudgeSessionList(judgeSessions)),
            loggerFactory.CreateLogger<ReviewCommentPosting>());

        StepMoves = new(runs, events, loggerFactory.CreateLogger<StepMoveRecording>());

        SilenceLoop = new(runs, events, power, time, loggerFactory.CreateLogger<SilenceWatchLoop>());

        Sweep = new(runs, workspaces, loggerFactory.CreateLogger<UnownedFolderSweep>());

        PublishedWork = new(
            runs, pullRequests, branches, board, loggerFactory.CreateLogger<PublishedWorkUndo>());

        DiscardNote = new(pullRequests, time, loggerFactory.CreateLogger<DiscardNotePosting>());

        RetryCommits = new(commits, baseMerge, seal);

        LoopLog = new(loggerFactory.CreateLogger<LoopDecisionLog>());

        Live = new(runs, time);

        Queueing = new(runs, runOptions, time, loggerFactory.CreateLogger<RunQueueing>());

        Stopping = new(
            runs, StepMoves, DraftPullRequests, reporter, events, Live, time, judgeAsking,
            loggerFactory.CreateLogger<StepStopping>());

        CommitPoints = new(commits, loggerFactory.CreateLogger<StepCommitPoints>());

        JudgePauses = new(runs, judgeSessions, time);

        RoundEnding = new(
            runs, judgeAsking, JudgePauses, DraftPullRequests, lockedFiles, Live, time,
            loggerFactory.CreateLogger<RoundEnding>());

        ReviewRounds = new(steps);

        Workspaces = new(
            runs, workspaces, StepMoves, Stopping, runOptions, time, loggerFactory.CreateLogger<RunWorkspaces>());

        Landing = new(
            landing,
            baseMerge,
            runs,
            StepMoves,
            DraftPullRequests,
            ReviewComment,
            reporter,
            events,
            Live,
            Stopping,
            CommitPoints,
            judgeAsking,
            loggerFactory.CreateLogger<RunLanding>(),
            JudgePauses,
            RoundEnding,
            LoopLog);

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
            judgeAsking,
            loggerFactory.CreateLogger<RunWalking>(),
            JudgePauses,
            RoundEnding,
            ReviewRounds);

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
            runs, StepMoves, events, Sweep, runOptions, time, judgeAsking, judgeSessions,
            loggerFactory.CreateLogger<RestartVisit>());
    }

    internal DraftPullRequestUpkeep DraftPullRequests { get; }

    internal ReviewCommentPosting ReviewComment { get; }

    internal StepMoveRecording StepMoves { get; }

    internal SilenceWatchLoop SilenceLoop { get; }

    internal UnownedFolderSweep Sweep { get; }

    internal PublishedWorkUndo PublishedWork { get; }

    internal DiscardNotePosting DiscardNote { get; }

    internal RetryCommits RetryCommits { get; }

    internal LoopDecisionLog LoopLog { get; }

    internal LiveAttempts Live { get; }

    internal RunQueueing Queueing { get; }

    internal StepStopping Stopping { get; }

    internal StepCommitPoints CommitPoints { get; }

    internal JudgePauses JudgePauses { get; }

    internal RoundEnding RoundEnding { get; }

    internal ReviewRoundEnding ReviewRounds { get; }

    internal RunWorkspaces Workspaces { get; }

    internal RunLanding Landing { get; }

    internal RunWalking Walking { get; }

    internal RunCancelling Cancelling { get; }

    internal RestartVisit Restart { get; }
}
