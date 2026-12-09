using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// Starts runs and moves them along whatever list of steps each one carries.
/// </summary>
/// <remarks>
/// <b>The engine decides by a step's kind, never its name.</b> Prepare, always first, cuts a
/// working copy; plan, edit, check and review are performed by an agent inside it, each ending in a
/// commit; approve is performed by a person, and the run waits there until they answer; land,
/// always last, pushes the branch and opens the pull request. The first and last
/// are deterministic git and GitHub calls and the ones between are the agent or the person, which is the trust boundary this project is built on — and because the
/// split falls exactly on step edges, a run's picture can show who did each part.
/// <para>
/// It is also the only thing that tells the project board a run is happening — the card taken when
/// a run starts, offered for review when a pull request opens. Both are settings and neither has a
/// default, so a tool nobody has configured changes nobody's board. Nothing here ever writes Done:
/// merging the pull request closes the issue and GitHub's own automation does that.
/// </para>
/// </remarks>
public interface IRunCoordinator
{
    /// <summary>
    /// Records a new run and, when there is room, starts its first step. Returns as soon as the run
    /// exists, not when it finishes — a first clone of a large repository takes minutes, and nothing
    /// should wait on that to draw a card.
    /// </summary>
    /// <remarks>
    /// With no room — the setting's limit of runs is reached, a run is already waiting, or the queue
    /// is held — the run is stored with no move made, <see cref="RunState.Queued"/>, and starts by
    /// itself when its turn comes (#200). The board is not told until it does.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// The list of steps cannot be run at all, or it or the request names an agent that is unknown
    /// or not available, or a model its agent does not offer. Its message is a sentence a person
    /// can read, and no run is created.
    /// </exception>
    Task<Run> StartAsync(StartRunRequest request, CancellationToken cancellationToken = default);

    IReadOnlyList<Run> All();

    Run? Find(string id);

    /// <summary>
    /// The run's steps that have words, in order — each step's file read out of the commit that
    /// sealed it.
    /// </summary>
    /// <remarks>
    /// The material a person reads before answering a gate: the plan, and the reviews since. A step
    /// with no commit, or whose file is not in its commit, has no words and is left out.
    /// </remarks>
    /// <returns>Null if there is no such run.</returns>
    Task<IReadOnlyList<StepWords>?> WordsAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Forgets a run, undoes what it published, and deletes its working copy. Undoing what it
    /// published is skipped for a local-only discard. Where the undo closed the run's pull request,
    /// found it already closed, or found the run had none, one line is left on the card's issue
    /// saying the run was discarded and how it ended.
    /// </summary>
    /// <remarks>
    /// Refused until the run has come to rest (#89), and refused while its pull request may still be
    /// open on GitHub (#513), so the run is kept to discard again. Takes no caller token for the
    /// undo, for the reason <see cref="MergeAsync"/> takes none: a browser hanging up mid-undo must
    /// not leave the run forgotten with its pull request still open. A local-only discard leaves the
    /// pull request open on purpose, so it is never refused for one that could not be closed; a run
    /// that has not ended or is not yet at rest is refused as for any discard.
    ///
    /// The line is written by <see cref="DiscardNotePosting"/> once the undo has dealt with the pull
    /// request, just before the row goes. Nothing is written for a merge through the board, for a
    /// local-only discard, for a pull request a person merged on GitHub first or one GitHub no
    /// longer has, for a discard that did not complete, or for a run with no card number, which has
    /// no issue to write on. A write GitHub refuses is logged and never stops the discard.
    /// </remarks>
    /// <param name="stopWaiting">Ends only the wait for a pass to unwind, before anything is undone.</param>
    /// <param name="localOnly">
    /// Forgets the run and its working copy and leaves GitHub as it is: the pull request stays open,
    /// the branch stays, and the card stays in its column. For a card already done, where the run
    /// is only a leftover on this computer and the person did not ask to undo the card.
    /// </param>
    /// <returns>
    /// Null if there is no such run; otherwise whether it was discarded. A run that cannot be
    /// discarded yet — it is still working, or its pass is still coming to rest — is a refusal rather
    /// than a failure: the discard did not apply, and the run is left exactly as it was.
    /// </returns>
    Task<PersonActionResult?> DiscardAsync(
        string id, CancellationToken stopWaiting = default, bool localOnly = false);

    /// <summary>
    /// Answers a run waiting at a person's step: writes the words into that step's file, commits
    /// and pushes it, and carries the run on from there.
    /// </summary>
    /// <remarks>
    /// The only way a waiting run moves, and the machine never answers its own gate. The answer is
    /// sealed before anything else happens, so an answer that could not be sealed leaves the run
    /// waiting rather than half moved. At a Decide decision the answer names which of the three it
    /// was — continue with feedback, continue without resolution, or pause — rather than leaving the
    /// coordinator to read the words back. Pause rests the run: nothing is sealed and nothing is
    /// cancelled, and a later <see cref="ResumeAsync"/> brings the three choices back.
    /// </remarks>
    /// <param name="heldFiles">
    /// Each open held file's Allow or Drop, when the decision carries them. A file named twice, or one
    /// the decision does not carry, is refused.
    /// </param>
    /// <param name="cardAnswer">
    /// Allow or Drop for an outside-written card the decision asks about, beside the decision's own
    /// choice. A card concern without it is asked again by Continue with feedback, and refuses
    /// Continue without resolution.
    /// </param>
    /// <returns>
    /// Null if there is no such run; otherwise whether the answer was taken. A run that is not
    /// waiting at a person's step is a refusal rather than a failure: the answer did not apply, and
    /// the run is left exactly as it was. A file or a commit that could not be written is also a
    /// refusal, because the answer is only taken when its file is sealed by its commit.
    /// </returns>
    Task<PersonActionResult?> AnswerAsync(
        string id,
        string words,
        DecideAnswer? answer = null,
        IReadOnlyList<HeldFileAnswer>? heldFiles = null,
        DecideAnswer? cardAnswer = null);

    /// <summary>
    /// Cancels a run that is working, waiting at a person's step, or paused at a decision: ends its
    /// agent now, and commits and pushes what the agent left.
    /// </summary>
    /// <remarks>
    /// A cancel ends the attempt, not the run: the working copy and the branch are kept and no pull
    /// request is opened, so a later retry (#74) has everything it needs. A run that has ended is
    /// refused, and so is one whose last step has started — publishing is short, and publishing
    /// half the work is worse than finishing it.
    /// <para>
    /// The agent is ended before this answers, but the work it was in the middle of may take
    /// minutes to come to rest. The request waits only <see cref="RunOptions.CancelWaitSeconds"/>
    /// for that: when it is still going, the result is <see cref="PersonActionResult.StillStopping"/>
    /// and the cancel finishes in the background, holding the run's writer slot until it does.
    /// </para>
    /// <para>
    /// Takes no caller token, for the reason <see cref="MergeAsync"/> takes none: once the agent
    /// has been ended, a browser hanging up must not leave the cancel half recorded.
    /// </para>
    /// </remarks>
    /// <returns>
    /// Null if there is no such run; otherwise whether it was cancelled. A run that cannot be
    /// cancelled — it has ended, or it has started publishing — is a refusal rather than a failure:
    /// the cancel did not apply, and the run is left exactly as it was.
    /// </returns>
    Task<PersonActionResult?> CancelAsync(string id);

    /// <summary>
    /// Retries an ended run: the same run, working copy and branch, carrying on from the step that
    /// ended it, which starts again from its recorded starting point as a fresh agent session.
    /// </summary>
    /// <remarks>
    /// What the ended attempt did is never thrown away: it is already on the branch, or is
    /// committed and pushed first. A failed, an interrupted and a cancelled run retry the same
    /// way; a person's step goes back to waiting and is answered again. A run that has not ended,
    /// a finished run, and a run whose working copy is gone are refused with a sentence. The
    /// agent's session is not resumed, and nothing is ever reset or force-pushed (<c>ADR-003</c>
    /// rules 2–4; <c>STEP_MOVES_SPEC.md</c> §5).
    /// </remarks>
    /// <param name="stopWaiting">
    /// Ends only the wait for a pass to unwind, before anything is retried.
    /// </param>
    /// <returns>
    /// Null if there is no such run; otherwise whether the run was retried. A run that cannot be
    /// retried — one that has not ended, a finished one, one whose working copy is gone, or one
    /// whose last pass is still stopping after the wait — is a refusal rather than a failure: the
    /// retry did not apply, and the run is left exactly as it was.
    /// </returns>
    Task<PersonActionResult?> RetryAsync(string id, CancellationToken stopWaiting = default);

    /// <summary>
    /// Resumes a run paused at a decision: the decision goes back to waiting, with its three
    /// choices. Nothing is cancelled and no pass starts.
    /// </summary>
    /// <remarks>
    /// A paused run is still live, so it is not retried: only leaving Paused is a resume. A run in
    /// any other state is refused with a sentence.
    /// </remarks>
    /// <returns>
    /// Null if there is no such run; otherwise whether the run was resumed. A run that cannot be
    /// resumed — one that is not paused — is a refusal rather than a failure: the resume did not
    /// apply, and the run is left exactly as it was.
    /// </returns>
    Task<PersonActionResult?> ResumeAsync(string id);

    /// <summary>
    /// The runs waiting to start, how many hold a place under the limit, and whether the queue is
    /// held.
    /// </summary>
    RunQueue Queue();

    /// <summary>
    /// Releases a queue that a run's allowance ending is holding, and starts the waiting runs there
    /// is room for.
    /// </summary>
    /// <remarks>
    /// Only a person does this. The allowance event carries no reset time, so the tool cannot tell
    /// when starting runs would work again. The step that held the queue is marked, so the same run
    /// running out again after a retry holds it again.
    /// </remarks>
    /// <returns>False when the queue is not held.</returns>
    bool ReleaseQueue();

    /// <summary>
    /// Merges the run's pull request, moves its card if that moment is mapped, and forgets the run.
    /// </summary>
    /// <remarks>
    /// The last thing a person does with a run, and the only moment the tool merges anything:
    /// whether to merge is their decision, expressed by pressing the button, and never a step the
    /// run reaches on its own.
    /// <para>
    /// Takes no caller token, on purpose. The merge is the one irreversible act here, and
    /// <c>gh</c> may already have merged by the time a caller could hang up, so this whole sequence
    /// is tied to the tool stopping rather than to the request that asked. Cancelling it partway
    /// would strand a merged pull request behind an unmoved card and an uncleared run.
    /// </para>
    /// </remarks>
    /// <param name="stopWaiting">
    /// Ends only the wait for a pass to unwind, before anything is merged, so a person who gives up
    /// or a tool that is stopping is not held by it.
    /// </param>
    /// <returns>
    /// Null if there is no such run. A run with no pull request is a refusal rather than a failure:
    /// there is nothing to merge, and the request did not apply. A GitHub that refuses to merge is
    /// neither — it is an upstream failure, and it arrives as <see cref="GitHubCliException"/> before
    /// this is ever built.
    /// </returns>
    /// <exception cref="GitHubCliException">GitHub refused the merge.</exception>
    Task<PersonActionResult?> MergeAsync(string id, CancellationToken stopWaiting = default);

    /// <summary>
    /// Visits every stored run once, meant to be called right after the tool starts.
    /// </summary>
    /// <remarks>
    /// No run survives a restart live — the agent process, this coordinator's background task and
    /// the narration are all gone with the process that made them. A run left with a step
    /// <c>Running</c> is ended where it stood rather than shown as working forever. A run that
    /// holds a draft and reads <c>interrupted</c> has its description rebuilt in the background, so
    /// GitHub says so without holding the start on a slow GitHub. Then it sweeps away the working
    /// copies no stored run names, which a process that stopped holding runs would otherwise
    /// strand on disk.
    /// </remarks>
    Task EndInterruptedRunsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Forgets the runs whose pull request ended outside the tool: a merged one is forgotten as the
    /// merge button forgets it, and a finished run whose pull request was closed is discarded as
    /// Discard does it. A failed, interrupted or cancelled run with a closed pull request is kept.
    /// </summary>
    /// <remarks>
    /// Reads GitHub once per repository for the runs that have ended, and only at startup and then
    /// at most once every five minutes. A merged run writes nothing on its card; a closed one gets
    /// Discard's line. Nothing here throws out of it, and the tool stopping ends the pass quietly.
    /// </remarks>
    Task LetGoOfMergedAndClosedAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Releases the working copy of every ended run whose ending is older than the setting says.
    /// </summary>
    /// <remarks>
    /// Only a failed, cancelled or interrupted run, or a finished run with no pull request, is a
    /// candidate. Before its folder goes, what the run left uncommitted is committed and pushed,
    /// and nothing is released unless GitHub already holds the same tip. The row stays, with its
    /// branch and any pull request; only <see cref="Run.Directory"/> is cleared. Meant for startup,
    /// once, after <see cref="LetGoOfMergedAndClosedAsync"/>. Nothing in it throws.
    /// </remarks>
    Task ReleaseExpiredRunsAsync(CancellationToken cancellationToken = default);
}

public sealed class RunCoordinator(
    IRunStore runs,
    IWorkspaceProvider workspaces,
    ITaskBriefBuilder briefs,
    IAgentStepRunner steps,
    IPersonStepRunner personSteps,
    IAgentHarnessRegistry agents,
    IAgentModels agentModels,
    ILandingStep landing,
    IBaseMerge baseMerge,
    IPullRequestClient pullRequests,
    IForgeSignIn signIn,
    IBranchClient branches,
    IRepositoryFiles repositoryFiles,
    IStepCommits commits,
    StepSeal seal,
    IHowARunGoesSource howARunGoes,
    PullRequestWords pullRequestWords,
    IRunStatusReporter reporter,
    IBoardStatusWriter board,
    IRunEventHub events,
    IWorkflowSource workflows,
    IMachinePower power,
    IOptionsMonitor<RunOptions> runOptions,
    TimeProvider time,
    ILogger<RunCoordinator> logger,
    ILoggerFactory loggerFactory,
    IConflictJudge judge,
    IJudgeSessions judgeSessions,
    ILockedFilesGuard lockedFiles) : IRunCoordinator, IDisposable
{
    /// <summary>
    /// Steps outlive the web request that asked for them, so they must not be cancelled when it
    /// ends. They are cancelled when the application stops, or when a person cancels their run
    /// through the run's own <see cref="LiveAttempt"/>.
    /// </summary>
    private readonly CancellationTokenSource _stopping = new();

    private static readonly TimeSpan LetGoEvery = TimeSpan.FromMinutes(5);

    private const string RepositoryFailurePrefix = "repository:";

    private const string RunFailurePrefix = "run:";

    private readonly ConcurrentDictionary<string, byte> _letGoFailures = new(StringComparer.Ordinal);

    private int _letGoRunning;

    private DateTimeOffset? _letGoStartedAt;

    private readonly CoordinatorParts _parts = new(
        runs,
        workspaces,
        briefs,
        steps,
        landing,
        baseMerge,
        pullRequests,
        branches,
        commits,
        seal,
        pullRequestWords,
        reporter,
        board,
        events,
        power,
        runOptions,
        time,
        loggerFactory,
        judge,
        judgeSessions,
        lockedFiles);

    public async Task<Run> StartAsync(StartRunRequest request, CancellationToken cancellationToken = default)
    {
        // Read as holding the review block before anything else looks at it, so a list saved before
        // the block (#77) runs as one that has it.
        var list = Workflow.WithReviewBlock(workflows.Steps());

        if (RunStartChecks.Unrunnable(list) is { } refusal)
        {
            throw new ArgumentException(refusal);
        }

        var found = await howARunGoes.FindAsync(
            request.Repository, request.BoardOwner, request.BoardNumber, request.Profile, cancellationToken);

        if (found.Notice is { } notice)
        {
            logger.LogWarning("{Notice}", notice);
        }

        if (found.Profile.Unread.Count > 0)
        {
            logger.LogWarning(
                "The profile {Profile} has keys this version does not read: {Keys}.",
                found.Profile.Used.Name,
                string.Join(", ", found.Profile.Unread));
        }

        var values = new RunValues(found.Profile);
        var writerCompactAt = CompactionPoint(request.CompactAt, "writer");
        var reviewerCompactAt = CompactionPoint(request.ReviewerCompactAt, "reviewer");
        var secondCompactAt = CompactionPoint(request.SecondReviewerCompactAt, "second reviewer");
        var writerValue = values.Role("Writer", request.Agent, request.Model, request.Effort);
        var reviewerValue = values.Role(
            "Reviewer", request.Reviewer, request.ReviewerModel, request.ReviewerEffort);
        var secondValue = values.Role(
            "SecondReviewer", request.SecondReviewer, request.SecondReviewerModel, request.SecondReviewerEffort);
        var judgeValue = values.Role("Judge", null, null, null);

        // A step may name its own agent (ADR-006), and that name must be one this tool can run
        // before a run exists, in the same sentence as the run's own. A step that names none is
        // not an error: the choice made at start is stamped on it below.
        var stepAgents = list.Select(step => AgentAndModelChoice.Named(step.Agent)).OfType<string>().ToList();

        foreach (var name in stepAgents)
        {
            if (!agents.Supports(name))
            {
                throw new ArgumentException(
                    $"Unknown agent '{name}'. Known agents: {string.Join(", ", agents.Names)}.");
            }
        }

        foreach (var (role, source, pick) in new[]
                 {
                     ("writer", writerValue.Source, writerValue.Pick),
                     ("reviewer", reviewerValue.Source, reviewerValue.Pick),
                     ("second reviewer", secondValue.Source, secondValue.Pick),
                 })
        {
            if (source == ValueSource.Automatic || string.IsNullOrWhiteSpace(pick.Agent))
            {
                continue;
            }

            if (!agents.Supports(pick.Agent))
            {
                throw new ArgumentException(
                    $"Unknown agent '{pick.Agent}'. Known agents: {string.Join(", ", agents.Names)}."
                    + values.SourceWords(source));
            }

            if (string.Equals(pick.Agent.Trim(), "off", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    $"Only the judge may be off, so the {role} cannot be 'off'."
                    + values.SourceWords(source));
            }
        }

        // Asked only once every name is known, because asking starts each agent's own program.
        var listed = await agentModels.ListAsync(cancellationToken);

        var writing = WithSource(
            () => AgentAndModelChoice.Chosen(writerValue.Pick.Agent, writerValue.Pick.Model, writerValue.Pick.Effort, listed),
            writerValue.Source,
            values);
        var reviewing = reviewerValue.Source == ValueSource.Automatic
            ? AgentAndModelChoice.Chosen(
                AgentAndModelChoice.OtherThan(writing.Agent, listed), null, null, listed)
            : WithSource(
                () => AgentAndModelChoice.Chosen(
                    reviewerValue.Pick.Agent, reviewerValue.Pick.Model, reviewerValue.Pick.Effort, listed),
                reviewerValue.Source,
                values);

        var second = secondValue.Source == ValueSource.Automatic
            ? AgentAndModelChoice.SecondReviewer(writing, reviewing, listed)
            : WithSource(
                () => AgentAndModelChoice.Chosen(
                    secondValue.Pick.Agent, secondValue.Pick.Model, secondValue.Pick.Effort, listed),
                secondValue.Source,
                values);

        // A step that names its own agent keeps its model unchecked: that is the workflow's
        // configuration, and #162 does not second-guess a configured one. Its agent still has to be
        // able to run at all.
        foreach (var name in stepAgents)
        {
            AgentAndModelChoice.Available(name, listed);
        }

        // A step that names only a model takes its agent from the choice above, so nobody ever
        // configured that pairing: it is judged like a model chosen at start, and stored as that
        // agent spells it. Stamped here, before a run exists, because a refusal comes from it.
        var namedReviewer = reviewerValue.Source == ValueSource.Automatic ? null : reviewerValue.Pick.Agent;
        var steps = list.Select(step => AgentAndModelChoice.Stamped(step, writing, reviewing, namedReviewer, listed)).ToList();

        // A card run again while an earlier run of it is still on the board sits where that run
        // moved it, so the column Discard puts it back in is the earliest run's — even if the
        // person moved the card by hand in between.
        var startedFrom = runs.All()
            .Where(other => request.ItemId is { Length: > 0 } && other.ItemId == request.ItemId)
            .OrderBy(other => other.StartedAt)
            .Select(other => other.StartedFromStatus)
            .FirstOrDefault(status => status is not null)
            ?? request.StartedFromStatus;

        // The loops' limits are resolved for this run and kept: a profile changed later never moves
        // the limit under a run already going, nor under its retry.
        var reviewRounds = values.Limit("ReviewRounds");
        var checkFixes = values.Limit("CheckFixes");
        var conflictRounds = values.Limit("ConflictRounds");
        var numbered = Workflow.NewSteps(steps.Select(step =>
                AgentAndModelChoice.Limited(step, reviewRounds.Value, checkFixes.Value, conflictRounds.Value)))
            .Select(step => AgentAndModelChoice.WithCompactAt(step, writerCompactAt, reviewerCompactAt))
            .ToList();

        // The level is resolved for this run and stamped on it, so a profile changed later never
        // changes what an existing run does.
        var levelValue = values.Level(request.Level);
        var level = ReviewLevels.Named(levelValue.Value)
            ?? throw new ArgumentException(
                $"Unknown review level '{levelValue.Value}'. Known levels: "
                + string.Join(", ", ReviewLevels.All.Select(known => known.Name))
                + "."
                + values.SourceWords(levelValue.Source));

        // The judge's pick is resolved now and kept on the run. A bad judge setting never refuses a
        // run: an agent this tool does not have leaves it with no judge (ADR-014 §1).
        JudgePick? picked = null;

        if (judgeValue.Source != ValueSource.Automatic
            && !string.IsNullOrWhiteSpace(judgeValue.Pick.Agent)
            && !string.Equals(judgeValue.Pick.Agent.Trim(), "off", StringComparison.OrdinalIgnoreCase))
        {
            picked = new JudgePick
            {
                Agent = judgeValue.Pick.Agent.Trim(),
                Model = judgeValue.Pick.Model,
                Effort = judgeValue.Pick.Effort,
            };

            if (!agents.Supports(picked.Agent))
            {
                logger.LogWarning(
                    "The conflict judge names an agent this tool cannot run ({Agent}), so this run has no judge.",
                    picked.Agent);

                picked = null;
            }
        }

        // Asked after every refusal, so a start that never becomes a run costs no gh call. A
        // cancellation passes through, as the other reads here do.
        string? startedBy = null;

        try
        {
            startedBy = (await signIn.LoginAsync(cancellationToken)).Trim() is { Length: > 0 } login
                ? login
                : null;
        }
        catch (GitHubCliException ex)
        {
            logger.LogWarning(ex, "The person who started this run could not be read from GitHub.");
        }

        var run = new Run
        {
            Id = WorkspaceNames.NewId(),
            Repository = request.Repository.Trim(),
            Agent = writing.Agent,
            Level = level.Name,
            Judge = picked,
            Picks = new RunPicks
            {
                Writer = new AgentPick
                {
                    Agent = writing.Agent,
                    Model = writing.Model,
                    Effort = writing.Effort,
                    CompactAt = writerCompactAt,
                    From = writerValue.Source,
                },
                Reviewer = new AgentPick
                {
                    Agent = reviewing.Agent,
                    Model = reviewing.Model,
                    Effort = reviewing.Effort,
                    CompactAt = reviewerCompactAt,
                    From = reviewerValue.Source,
                },
                SecondReviewer = new AgentPick
                {
                    Agent = second.Agent,
                    Model = second.Model,
                    Effort = second.Effort,
                    CompactAt = secondCompactAt,
                    From = secondValue.Source,
                },
                Profile = values.Profile,
                StartedBy = startedBy,
                JudgeFrom = judgeValue.Source,
                LevelFrom = levelValue.Source,
                ReviewRoundsFrom = reviewRounds.Source,
                CheckFixesFrom = checkFixes.Source,
                ConflictRoundsFrom = conflictRounds.Source,
            },
            CardNumber = request.CardNumber,
            CardTitle = request.CardTitle?.Trim() ?? "",
            CardUrl = request.CardUrl,
            ItemId = request.ItemId,
            StartedFromStatus = startedFrom,
            StartedAt = time.GetUtcNow(),
            Steps = numbered,
            NextStepId = numbered.Count + 1,
        };

        return _parts.Queueing.StartOrQueue(run, StartFresh, TryStartQueued, _stopping.Token);
    }

    /// <summary>The choice, with where it came from said after a refusal that names it.</summary>
    private static AgentChoice WithSource(Func<AgentChoice> choose, ValueSource source, RunValues values)
    {
        try
        {
            return choose();
        }
        catch (ArgumentException ex)
        {
            throw new ArgumentException(ex.Message + values.SourceWords(source), ex);
        }
    }

    /// <summary>A point the Run choices named, or a refusal before any agent is asked.</summary>
    private static int? CompactionPoint(int? point, string role)
    {
        if (point is not { } chosen || HarnessOptions.IsUsablePoint(chosen))
        {
            return point;
        }

        throw new ArgumentException(
            $"The {role}'s compaction point must be {HarnessOptions.RangeWords}.");
    }

    /// <summary>Makes a fresh attempt for a run the queue is starting, and launches its work.</summary>
    private void StartFresh(string runId)
    {
        var attempt = _parts.Live.Begin(runId, _stopping.Token);

        _parts.Walking.Launch(
            runId,
            attempt,
            () => _parts.Walking.WorkAsync(runId, attempt, _stopping.Token),
            StartWaitingRuns,
            _stopping.Token);
    }

    /// <summary>Starts a waiting run under its one-writer slot, or leaves it alone.</summary>
    private bool TryStartQueued(string runId)
    {
        if (!_parts.Live.TryHoldWriter(runId))
        {
            return false;
        }

        try
        {
            // Null when the run was discarded or cancelled since it was read.
            if (_parts.StepMoves.Moving(runId, RunWorkspaces.PreparePosition, StepEvent.Start) is null)
            {
                return false;
            }

            StartFresh(runId);

            return true;
        }
        finally
        {
            _parts.Live.ReleaseWriter(runId);
        }
    }

    private void StartWaitingRuns() => _parts.Queueing.StartWaitingRuns(TryStartQueued, _stopping.Token);

    /// <summary>
    /// The run's background work under way in this process — its pass, and the rest of a cancel
    /// that answered before that pass came to rest — as a task that completes once all of it has
    /// finished, down to offering the queue its room; a finished task when there is none.
    /// </summary>
    /// <remarks>
    /// Nothing in the coordinator reads it to decide anything. It is for tests, which await it to
    /// know the moment a run's background work has come to rest, rather than reading the run on a
    /// timer and guessing how long the work takes on a busy machine (#620).
    /// </remarks>
    public Task WorkUnderWay(string id) => _parts.Live.UnderWay(id);

    /// <summary>
    /// Every run's background work under way in this process, as a task that completes once none
    /// is; a finished task when there is none.
    /// </summary>
    /// <remarks>
    /// For tests, as <see cref="WorkUnderWay"/> is. One count across all runs, rather than a look at
    /// each run in turn, which could see none under way in the moment a run that is finishing
    /// starts the next one from the queue (#620).
    /// </remarks>
    public Task AllWorkUnderWay() => _parts.Live.AllUnderWay();

    public RunQueue Queue() => _parts.Queueing.Queue();

    public bool ReleaseQueue() => _parts.Queueing.ReleaseQueue(TryStartQueued, _stopping.Token);

    public IReadOnlyList<Run> All() => runs.All();

    public Run? Find(string id) => runs.Find(id);

    public async Task<IReadOnlyList<StepWords>?> WordsAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        // A run that never got its working copy has nothing readable yet, which is an empty answer
        // rather than a refusal: the page has a run to draw, just no words for it. A copy already
        // gone — deleted by hand, or lost on a restart — is the same answer, because git cannot be
        // asked anything in a folder that is not there.
        if (run.Directory is not { Length: > 0 } directory || !Directory.Exists(directory))
        {
            return [];
        }

        var words = new List<StepWords>();

        for (var position = 0; position < run.Steps.Count; position++)
        {
            var step = run.Steps[position];

            // No commit means the step left nothing sealed anywhere: a step not reached yet, a
            // person's gate still waiting, or one whose commit failed. None of those has words.
            if (step.Commit is not { Length: > 0 } commit)
            {
                continue;
            }

            string text;

            try
            {
                text = StepFiles.WithoutFindings(await commits.FileAsync(
                    directory, commit, StepFiles.PathOf(run, step.Id, step), cancellationToken));
            }
            catch (GitCommandException)
            {
                // The copy may have gone away between two reads — a Discard releasing it partway
                // through this one — or one git may have taken too long. Either way this step has
                // no words, and a timeout leaves the steps around it readable. A copy that is
                // really gone fails fast on ProcessRunner's own directory check, so the steps
                // after it cost almost nothing to ask and come back empty too.
                continue;
            }

            // A missing file is the ordinary answer for a step stored before files existed, and for
            // one whose file could not be written. It has no words to show, so it is left out
            // rather than shown as an empty step the page would have to explain.
            if (text.Length > 0)
            {
                words.Add(new StepWords { Position = position, Name = step.Name, Words = text });
            }
        }

        return words;
    }

    public Task<PersonActionResult?> DiscardAsync(
        string id, CancellationToken stopWaiting = default, bool localOnly = false) =>
        WithWriterSlotAsync(id, () => DiscardHeldAsync(id, undoPublished: !localOnly, stopWaiting));

    public async Task LetGoOfMergedAndClosedAsync(CancellationToken cancellationToken = default)
    {
        // One pass at a time; a call that arrives mid-pass leaves at once and does not touch the clock.
        if (Interlocked.CompareExchange(ref _letGoRunning, 1, 0) != 0)
        {
            return;
        }

        try
        {
            var startedAt = time.GetUtcNow();

            if (_letGoStartedAt is { } last && startedAt - last < LetGoEvery)
            {
                return;
            }

            _letGoStartedAt = startedAt;

            using var pass = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token, cancellationToken);

            try
            {
                await LetGoAsync(pass.Token);
            }
            catch (OperationCanceledException)
            {
                // The tool or the caller stopped the pass; the next one looks again.
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not let go of runs whose pull request ended outside the tool.");
            }
        }
        finally
        {
            Interlocked.Exchange(ref _letGoRunning, 0);
        }
    }

    private IReadOnlyList<Run> LetGoCandidates() =>
        [.. runs.All().Where(run =>
            run.PullRequestNumber is not null
            && run.State.IsEnded()
            && !_parts.Live.IsStopping(run.Id))];

    private async Task LetGoAsync(CancellationToken token)
    {
        var candidates = LetGoCandidates();
        var states = new Dictionary<string, IReadOnlyDictionary<int, PullRequestState>>(StringComparer.Ordinal);

        // Read before any slot is taken: a slot held across a slow gh would make a person's buttons
        // answer "busy" for no reason.
        foreach (var group in candidates.GroupBy(run => run.Repository, StringComparer.Ordinal))
        {
            if (_stopping.IsCancellationRequested)
            {
                return;
            }

            var numbers = group.Select(run => run.PullRequestNumber!.Value).Distinct().ToList();

            try
            {
                states[group.Key] = await pullRequests.StatesAsync(group.Key, numbers, token);
                _letGoFailures.TryRemove(RepositoryFailurePrefix + group.Key, out _);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (_letGoFailures.TryAdd(RepositoryFailurePrefix + group.Key, 0))
                {
                    logger.LogWarning(
                        ex,
                        "Could not read the pull request states for {Repository}, so its runs are kept this pass.",
                        group.Key);
                }
            }
        }

        foreach (var run in candidates)
        {
            if (_stopping.IsCancellationRequested)
            {
                return;
            }

            // A repository whose read was refused is skipped whole for this pass.
            if (!states.TryGetValue(run.Repository, out var inRepository))
            {
                continue;
            }

            var number = run.PullRequestNumber!.Value;

            if (!inRepository.TryGetValue(number, out var state))
            {
                if (_letGoFailures.TryAdd(RunFailurePrefix + run.Id, 0))
                {
                    logger.LogWarning(
                        "GitHub has no pull request #{Number} for run {RunId}, so the run is kept this pass.",
                        number,
                        run.Id);
                }

                continue;
            }

            _letGoFailures.TryRemove(RunFailurePrefix + run.Id, out _);

            try
            {
                if (state is PullRequestState.Merged)
                {
                    await WithWriterSlotAsync(
                        run.Id, () => DiscardHeldAsync(run.Id, undoPublished: false, token));
                }
                else if (state is PullRequestState.Closed && run.State is RunState.Finished)
                {
                    await WithWriterSlotAsync(
                        run.Id, () => DiscardHeldAsync(run.Id, undoPublished: true, token));
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Could not let go of run {RunId} after pull request #{Number} ended.",
                    run.Id,
                    number);
            }
        }

        ForgetStaleFailureKeys();
    }

    /// <summary>
    /// Drops the remembered failures that no longer describe anything, so a later one is logged again.
    /// </summary>
    private void ForgetStaleFailureKeys()
    {
        var repositories = LetGoCandidates().Select(run => run.Repository).ToHashSet(StringComparer.Ordinal);

        foreach (var key in _letGoFailures.Keys)
        {
            if (key.StartsWith(RepositoryFailurePrefix, StringComparison.Ordinal))
            {
                if (!repositories.Contains(key[RepositoryFailurePrefix.Length..]))
                {
                    _letGoFailures.TryRemove(key, out _);
                }
            }
            else if (key.StartsWith(RunFailurePrefix, StringComparison.Ordinal)
                     && runs.Find(key[RunFailurePrefix.Length..]) is null)
            {
                _letGoFailures.TryRemove(key, out _);
            }
        }
    }

    public async Task ReleaseExpiredRunsAsync(CancellationToken cancellationToken = default)
    {
        var days = runOptions.CurrentValue.ReleaseEndedRunsAfterDays;

        if (days <= 0)
        {
            return;
        }

        using var pass = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token, cancellationToken);

        IReadOnlyList<Run> candidates;

        try
        {
            candidates = runs.All();
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex, "Could not read the stored runs, so no ended run is released this pass.");

            return;
        }

        foreach (var candidate in candidates)
        {
            if (_stopping.IsCancellationRequested || pass.IsCancellationRequested)
            {
                return;
            }

            if (!ReleaseCandidate(candidate, days))
            {
                continue;
            }

            try
            {
                await WithWriterSlotAsync(
                    candidate.Id, () => ReleaseExpiredRunHeldAsync(candidate.Id, days, pass.Token));
            }
            catch (OperationCanceledException) when (pass.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex, "Could not release the working copy of ended run {RunId}", candidate.Id);
            }
        }
    }

    /// <summary>Whether a run is ended, old enough, and still names a folder to release.</summary>
    private bool ReleaseCandidate(Run run, int days)
    {
        if (run.Directory is not { Length: > 0 })
        {
            return false;
        }

        var counted = run.State is RunState.Failed or RunState.Cancelled or RunState.Interrupted
            || (run.State is RunState.Finished && run.PullRequestNumber is null);

        if (!counted)
        {
            return false;
        }

        // TotalDays rather than TimeSpan.FromDays: a hand-typed setting of millions must not
        // overflow the multiplication FromDays makes.
        var endedAt = run.FinishedAt ?? run.StartedAt;

        return (time.GetUtcNow() - endedAt).TotalDays >= days;
    }

    /// <summary>The release itself, with the run's one-writer slot already held by the caller.</summary>
    private async Task<PersonActionResult?> ReleaseExpiredRunHeldAsync(
        string id, int days, CancellationToken token)
    {
        // Read again with the slot held: a person's retry, discard or answer may have moved the run
        // between the pass choosing it and reaching it.
        if (runs.Find(id) is not { } run || !ReleaseCandidate(run, days))
        {
            return null;
        }

        if (_parts.Live.IsStopping(id))
        {
            return null;
        }

        // An interrupted run's draft is rebuilt from this copy in the background at startup.
        await _parts.Live.UnderWay(id);

        if (run.Directory is not { Length: > 0 } directory)
        {
            return null;
        }

        var workingCopy = File.Exists(Path.Combine(directory, ".git"))
            || Directory.Exists(Path.Combine(directory, ".git"));

        if (workingCopy)
        {
            if (run.State is not RunState.Finished)
            {
                await WriteLeftoversAsync(run, directory, token);
            }

            if (run.Branch is not { Length: > 0 } branch)
            {
                logger.LogWarning("Run {RunId} has no branch, so its working copy is kept.", id);

                return null;
            }

            if (!await SameTipAsync(run, branch, directory, token))
            {
                return null;
            }
        }

        var workspace = _parts.Workspaces.Take(run);

        if (workspace is null)
        {
            logger.LogWarning("Run {RunId} has no working-copy handle, so its folder is kept.", id);

            return null;
        }

        try
        {
            await workspaces.ReleaseAsync(workspace, deleteBranch: workingCopy, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not release the working copy for run {RunId}", id);

            return null;
        }

        events.Forget(id);
        runs.Update(id, row => row with { Directory = null });

        return null;
    }

    /// <summary>
    /// Commits and pushes what an unfinished run's last attempt left, naming the step as retry does.
    /// </summary>
    private async Task WriteLeftoversAsync(Run run, string directory, CancellationToken token)
    {
        if (run.CurrentPosition is not { } position)
        {
            return;
        }

        var pair = ReviewPair.Containing(run, position);
        var positions = pair is { } round
            ? ReviewPair.NotSucceeded(run, round)
            : [position];

        if (positions.Count == 0)
        {
            return;
        }

        var lead = positions[0];
        var step = run.Steps[lead];

        if (step.Kind == RunStepKind.Prepare)
        {
            return;
        }

        foreach (var at in positions)
        {
            await _parts.RetryCommits.RestorePartnerAsync(run, at, directory, token);
        }

        if (await commits.AnythingChangedAsync(directory, token))
        {
            await _parts.RetryCommits.CommitLeftBehindAsync(
                run, lead, step, directory, step.Attempt, token);
        }
    }

    /// <summary>Whether GitHub's branch holds exactly the tip the working copy is on.</summary>
    private async Task<bool> SameTipAsync(
        Run run, string branch, string directory, CancellationToken token)
    {
        string local;

        try
        {
            local = await commits.HeadAsync(directory, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex, "Could not read the working copy's tip for run {RunId}, so it is kept.", run.Id);

            return false;
        }

        RepositoryHead github;

        try
        {
            github = await repositoryFiles.HeadAsync(run.Repository, branch, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex, "Could not read {Branch} on GitHub for run {RunId}, so it is kept.", branch, run.Id);

            return false;
        }

        if (github.Commit is not { Length: > 0 } tip
            || !string.Equals(local, tip, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning(
                "Run {RunId} has a tip GitHub does not hold, so its working copy is kept.", run.Id);

            return false;
        }

        return true;
    }

    /// <summary>The discard itself, with the run's one-writer slot already held by the caller.</summary>
    /// <param name="undoPublished">
    /// False for <see cref="MergeAsync"/>, which has just merged the pull request or read it as
    /// merged, so there is nothing to undo and no need to read its state again; for a local-only
    /// discard, which leaves what the run published alone; and for
    /// <see cref="LetGoOfMergedAndClosedAsync"/> finding a pull request merged outside the tool.
    /// </param>
    private async Task<PersonActionResult?> DiscardHeldAsync(
        string id, bool undoPublished, CancellationToken stopWaiting = default)
    {
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        if (!run.State.IsEnded())
        {
            return PersonActionResult.Refused("This run has not ended, so cancel it first, then discard it.");
        }

        if (await NotYetAtRestAsync(id, stopWaiting) is { } notResting)
        {
            return notResting;
        }

        UndoPullRequest? pullRequest = null;

        if (undoPublished)
        {
            var undo = await _parts.PublishedWork.UndoPublishedAsync(run, _stopping.Token);

            // The undo was cut short, so the run is kept for a Discard after the restart to finish.
            if (_stopping.IsCancellationRequested)
            {
                return PersonActionResult.Refused("The tool is stopping, so the run is kept to be discarded once it starts again.");
            }

            if (!undo.DealtWith)
            {
                return PersonActionResult.Refused("The pull request could not be closed on GitHub, so the run was kept. Try discarding again.");
            }

            pullRequest = undo.PullRequest;
        }

        var workspace = _parts.Workspaces.Take(run);

        if (workspace is not null)
        {
            try
            {
                await workspaces.ReleaseAsync(workspace, _stopping.Token);
            }
            catch (Exception ex)
            {
                // Losing the folder is untidy; refusing to forget the run because of it would be
                // worse, because then the board keeps a row nobody can clear.
                logger.LogWarning(ex, "Could not release the working copy for run {RunId}", id);
            }
        }

        // Ends any browser tab still watching this run's transcript and frees what it was holding
        // for one, rather than leaving it to answer for a run that no longer exists.
        events.Forget(id);

        // The row is the last place these facts live, so the line is written before it goes.
        if (pullRequest is UndoPullRequest.None or UndoPullRequest.Closed)
        {
            await _parts.DiscardNote.PostAsync(run, _stopping.Token);
        }

        runs.Remove(id);

        // Work under way settles its own attempt; a run waiting at a gate has none left to do it.
        if (_parts.Live.TryGet(id, out var attempt))
        {
            lock (attempt)
            {
                if (!attempt.Settled && !attempt.Cancelling && attempt.Work.IsCompleted)
                {
                    _parts.Live.Settle(id, attempt);
                }
            }
        }

        // The run may have been the one holding the queue.
        StartWaitingRuns();

        return new PersonActionResult { Succeeded = true, Detail = "The run was discarded." };
    }

    public Task<PersonActionResult?> AnswerAsync(
        string id,
        string words,
        DecideAnswer? answer = null,
        IReadOnlyList<HeldFileAnswer>? heldFiles = null,
        DecideAnswer? cardAnswer = null) =>
        WithWriterSlotAsync(id, () => AnswerHeldAsync(id, words, answer, heldFiles, cardAnswer));

    private async Task<PersonActionResult?> AnswerHeldAsync(
        string id,
        string words,
        DecideAnswer? answer,
        IReadOnlyList<HeldFileAnswer>? heldFiles,
        DecideAnswer? cardAnswer)
    {
        // Held under the run's one writer slot, so a second answer or a cancel cannot race this one
        // in the same working copy. Read only with the lock held. A request that read the run
        // before taking it could be carrying a snapshot of a gate that another answer has since
        // sealed, and answering from that snapshot would seal the gate twice and start a second walk
        // over one working copy.
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        if (WaitingAt(run) is not { } position)
        {
            return PersonActionResult.Refused("This run is not waiting for a person to answer.");
        }

        var step = run.Steps[position];
        var deciding = LoopRules.IsDecision(step);
        var open = step.Concerns?
            .Where(concern => concern.Kind == PauseConcernKind.LockedFiles
                && concern.Answer is null
                && concern.File is { Length: > 0 })
            .ToList() ?? [];
        var openCards = step.Concerns?
            .Where(concern => concern.Kind == PauseConcernKind.OutsideCard && concern.Answer is null)
            .ToList() ?? [];
        var sent = heldFiles ?? [];

        // A decision is answered by its choice, which its move names (ADR-009 §5). Words alone
        // there would be recorded as a plain answer and resolve nothing, leaving the loop
        // neither carried on nor ended.
        if (deciding && answer is null)
        {
            return PersonActionResult.Refused(
                "This run is at a decision: choose continue with feedback, continue without resolution or pause.");
        }

        // Every decision offers the same choices, each held file's Allow or Drop travelling beside them.
        if (deciding && !LoopRules.ChoicesAt(step).Contains(answer!.Value))
        {
            return PersonActionResult.Refused($"This decision does not offer {answer}.");
        }

        // Pause is not an answer to the loop: the run rests where it is, nothing is sealed and
        // nothing is cancelled. This request already holds the run's one writer slot. It comes
        // before the held files are read, so it writes nothing but the pause, whatever was sent.
        if (deciding && answer == DecideAnswer.Pause)
        {
            if (_parts.StepMoves.Moving(id, position, StepEvent.Pause) is null)
            {
                return runs.Find(id) is null
                    ? null
                    : PersonActionResult.Refused("The run had moved on and could not be paused.");
            }

            logger.LogInformation("Run {RunId} was paused at {Step}.", id, run.Steps[position].Name);

            return new PersonActionResult { Succeeded = true, Detail = "The run was paused." };
        }

        var answers = new Dictionary<string, DecideAnswer>(StringComparer.Ordinal);

        if (cardAnswer is { } cardChoice)
        {
            if (cardChoice is not (DecideAnswer.Allow or DecideAnswer.Drop))
            {
                return PersonActionResult.Refused("A card written by someone outside the repository may only be allowed or dropped.");
            }

            if (openCards.Count == 0)
            {
                return PersonActionResult.Refused(
                    "This decision does not ask about a card written by someone outside the repository.");
            }
        }

        foreach (var one in sent)
        {
            if (!answers.TryAdd(one.File, one.Answer))
            {
                return PersonActionResult.Refused($"The held file `{one.File}` was named twice in one answer.");
            }

            if (one.Answer is not (DecideAnswer.Allow or DecideAnswer.Drop))
            {
                return PersonActionResult.Refused($"`{one.File}` may only be allowed or dropped.");
            }

            if (!open.Any(concern => concern.File == one.File))
            {
                return PersonActionResult.Refused($"`{one.File}` is not a held file this decision asks about.");
            }
        }

        var unanswered = open
            .Where(concern => !answers.ContainsKey(concern.File!))
            .ToList();

        // A held file is never published unanswered, so the run cannot be carried on as it is
        // until each one has its Allow or Drop.
        if (deciding && answer == DecideAnswer.ContinueWithoutResolution && unanswered.Count > 0)
        {
            return PersonActionResult.Refused(
                $"Continue anyway is refused while `{unanswered[0].File}` has neither "
                    + "Allow nor Drop: a held file is never published unanswered.");
        }

        if (deciding && answer == DecideAnswer.ContinueWithoutResolution && openCards.Count > 0 && cardAnswer is null)
        {
            return PersonActionResult.Refused(
                "Continue anyway is refused while the card written by someone outside the "
                    + "repository has neither Allow nor Drop: it is never run unanswered.");
        }

        var attempt = _parts.Live.AttemptFor(id, _stopping.Token);

        PersonStepResult result;

        try
        {
            result = await personSteps.AnswerAsync(
                run, position, words, attempt.Token, deciding ? answer : null, sent);
        }
        catch (Exception ex)
        {
            // The same boundary the agent loop keeps: nothing a step runner throws should reach
            // a caller as a crash. An exception this late sealed nothing, so the run is left
            // where it was — still waiting, and answerable again once the cause is dealt with.
            logger.LogError(
                ex, "Run {RunId} could not take the answer at {Step}", id, run.Steps[position].Name);

            return PersonActionResult.Refused("The answer could not be written, so the run is still waiting.");
        }

        if (!result.Succeeded)
        {
            // Nothing was sealed, so the run is left exactly where it was, still waiting.
            return PersonActionResult.Refused(result.Detail);
        }

        // The caller names the event: at a decision the answer itself, so the choice outlives
        // the process (ADR-009 §5). Pause rested the run and never reaches here.
        var answered = !deciding ? StepEvent.Answer : answer switch
        {
            DecideAnswer.ContinueWithFeedback => StepEvent.ContinueWithFeedback,
            DecideAnswer.ContinueWithoutResolution => StepEvent.ContinueWithoutResolution,
            _ => StepEvent.Answer,
        };

        var choice = deciding ? answer : null;

        // The loop decides before the write, so its change is written with the answer that
        // decided it (#194, #268). An answer the loop cannot take is still recorded, with only
        // a warning.
        var decision = choice is { } decisionAnswer
            ? LoopRules.AfterAnswer(
                run,
                position,
                decisionAnswer,
                [.. sent.Where(one => one.Answer == DecideAnswer.Drop).Select(one => one.File)],
                unanswered)
            : null;

        if (decision?.NotTakenWarning is { } warning)
        {
            logger.LogWarning(warning, id);
        }

        // The answer is recorded in the same write as its sentence, so the reason is read back
        // without the ending even when the loop takes no change after it.
        Run? recorded;

        try
        {
            recorded = _parts.StepMoves.Moving(
                id,
                position,
                answered,
                choice is { } chosen && run.Steps[position].Detail is { } reason
                    ? LoopRules.AnsweredSentence(reason, chosen)
                    : result.Detail,
                otherChanges: current =>
                {
                    var answeredRun = current
                        .Recording(position, result.Commit, sessionId: null)
                        .WithStep(position, step => step with
                        {
                            Decision = choice ?? step.Decision,
                            Concerns = step.Concerns is { } concerns
                                ? [.. concerns.Select(concern => concern switch
                                {
                                    { Kind: PauseConcernKind.LockedFiles, File: { } file }
                                        when answers.TryGetValue(file, out var one) =>
                                        concern with { Answer = one },
                                    { Kind: PauseConcernKind.OutsideCard, Answer: null }
                                        when cardAnswer is not null =>
                                        concern with { Answer = cardAnswer },
                                    _ => concern,
                                })]
                                : null,
                        });

                    return decision?.Change is { } change ? answeredRun.Applying(change) : answeredRun;
                });
        }
        catch (InvalidOperationException ex)
        {
            // One write, so the store rolled the answer back with its loop's change and the run
            // still waits at the decision, where the person can answer it again (#194, #268).
            logger.LogError(
                ex, "Run {RunId} could not record the answer at {Step} with its loop's change", id, run.Steps[position].Name);

            return PersonActionResult.Refused("The answer could not be recorded, so the run is still waiting.");
        }

        if (recorded is null)
        {
            return runs.Find(id) is null
                ? null
                : PersonActionResult.Refused("The answer was sealed, but the run had moved on and could not record it.");
        }

        if (decision is { Change: not null } decided)
        {
            _parts.LoopLog.LogAfterAnswer(id, decided, sent);
        }

        // The answer is a step that wrote a commit, so the draft's account is one step stale
        // the moment it lands: rebuilt before the run carries on. Both happen after this
        // request returns — the rebuild asks GitHub, and what comes next is an agent's work —
        // so a person who sent an answer is not left holding a browser connection open.
        // A restart closed every transcript, and this answer's next pass would publish into one.
        events.Reopen(id);

        // The held-file pause the answer's own write added, if any: a reading that leaves a
        // question open joins it rather than adding a second pause (ADR-014, addendum of 2026-10-14).
        var heldPauseAdded = decision?.Change?.Added is { Count: > 0 } added
            && added[0].Origin == RunStepOrigin.LockedFiles;

        // The judge takes minutes to read an answer, so the reading and the asking again are a
        // second write, outside the request that recorded the answer.
        _parts.Walking.Launch(
            id,
            attempt,
            async () =>
            {
                await _parts.DraftPullRequests.KeepPullRequestCurrentAsync(id, position, _stopping.Token);

                if (await _parts.Walking.ReadAnswerAsync(id, position, heldPauseAdded, attempt, _stopping.Token))
                {
                    await _parts.DraftPullRequests.KeepPullRequestCurrentAsync(id, position, _stopping.Token);
                }

                await _parts.Walking.ContinueAsync(id, position + 1, attempt, _stopping.Token);
            },
            StartWaitingRuns,
            _stopping.Token);

        logger.LogInformation("Run {RunId} was answered at {Step}.", id, run.Steps[position].Name);

        return new PersonActionResult { Succeeded = true, Detail = result.Detail };
    }

    public async Task<PersonActionResult?> CancelAsync(string id)
    {
        // The same one-writer slot an answer takes, so a cancel never races an answer being sealed
        // into the same working copy. It takes the slot itself rather than through the helper,
        // because the background task it hands the slot to releases it.
        if (!_parts.Live.TryHoldWriter(id))
        {
            return BusyOrUnknown(id);
        }

        // The slot is the cancelling's to release: right away for a refusal, and otherwise only by
        // the background task once the run's work has come to rest.
        return await _parts.Cancelling.CancelHeldAsync(id, StartWaitingRuns, _stopping.Token);
    }

    public Task<PersonActionResult?> RetryAsync(string id, CancellationToken stopWaiting = default) =>
        WithWriterSlotAsync(id, () => RetryHeldAsync(id, stopWaiting));

    private async Task<PersonActionResult?> RetryHeldAsync(string id, CancellationToken stopWaiting)
    {
        // Read only with the slot held, so a request that read the run before taking it cannot
        // retry from a snapshot another answer, cancel or retry has since moved past.
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        // A run that is working, waiting at a person's step, or stopped between two steps has
        // not ended; a finished run has nothing to go back to.
        if (!run.State.IsEnded())
        {
            return PersonActionResult.Refused("This run has not ended, so there is nothing to retry.");
        }

        if (run.State is RunState.Finished)
        {
            return PersonActionResult.Refused("This run has finished, so there is nothing to retry.");
        }

        // An end-of-run judge session keeps the ended run's pass alive; it is stopped and waited
        // for before the retry goes on, and never for a retry refused above (ADR-014 §2, decision 4).
        // Waiting is what keeps a failing pass's report from reaching the board after this retry
        // reports Started.
        if (await NotYetAtRestAsync(id, stopWaiting) is { } notResting)
        {
            return notResting;
        }

        // The ended step is the run's one step that failed, was interrupted or was cancelled, or
        // every reviewer of its round that did not succeed (ADR-013 §5).
        if (run.CurrentPosition is not { } position)
        {
            return PersonActionResult.Refused("This run has no step to retry.");
        }

        var pair = ReviewPair.Containing(run, position);
        var positions = pair is { } round
            ? ReviewPair.NotSucceeded(run, round)
            : [position];

        if (positions.Count == 0)
        {
            return PersonActionResult.Refused("This run has no step to retry.");
        }

        var lead = positions[0];
        var step = run.Steps[lead];

        // Prepare has no working copy to go back to, and neither has a run that never made one.
        if (step.Kind == RunStepKind.Prepare || run.Directory is not { Length: > 0 } directory)
        {
            return PersonActionResult.Refused("This run has no working copy to retry from, so run the card again.");
        }

        // A folder with no .git in it is no working copy, only what a deletion left, and git can
        // be asked nothing there (#538).
        if (!File.Exists(Path.Combine(directory, ".git")) && !Directory.Exists(Path.Combine(directory, ".git")))
        {
            return PersonActionResult.Refused("This run's working copy is gone, so run the card again.");
        }

        if (_parts.Workspaces.Find(run) is null)
        {
            return PersonActionResult.Refused("This run's working copy cannot be rebuilt, so run the card again.");
        }

        // A tool's or an agent's step that started but recorded no starting point cannot be
        // taken back to the point it began at (#190). A step that ended before it began changed
        // nothing, and a person's step never started.
        var wentBack = positions.Any(at =>
            run.Steps[at].Performer != RunPerformer.Person && run.Steps[at].StartedAt is not null);

        if (wentBack && positions.Any(at =>
                run.Steps[at].Performer != RunPerformer.Person
                && run.Steps[at].StartedAt is not null
                && run.Steps[at].StartCommit is not { Length: > 0 }))
        {
            return PersonActionResult.Refused("This step started but recorded no starting point, so it cannot be retried.");
        }

        // A pair goes back to the round's last commit, which holds the code both reviewed; with
        // neither having recorded a commit, that is the commit both started from (ADR-013 §5).
        var goBack = pair is { } reviewed
            ? RoundLastCommit(run, reviewed)
            : step.StartCommit;

        var name = Name(step);
        var attempt = step.Attempt;
        string? head;

        try
        {
            foreach (var at in positions)
            {
                // A reviewer stopped with its partner's words still moved aside leaves the working
                // copy without them, and the commit below stages everything.
                await _parts.RetryCommits.RestorePartnerAsync(run, at, directory, _stopping.Token);
            }

            // What the ended attempt left is committed, never discarded.
            if (await commits.AnythingChangedAsync(directory, _stopping.Token))
            {
                await _parts.RetryCommits.CommitLeftBehindAsync(run, lead, step, directory, attempt, _stopping.Token);
            }

            if (wentBack && goBack is { Length: > 0 })
            {
                await _parts.RetryCommits.GoBackAsync(
                    run, lead, step, directory, name, attempt, goBack, _stopping.Token);
            }

            head = step.Performer == RunPerformer.Person
                ? null
                : await commits.HeadAsync(directory, _stopping.Token);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} could not record its retry", id);

            return PersonActionResult.Refused(
                "What the run left could not be committed, so it was not retried. Its commits "
                + "so far are kept, and it can be retried again.");
        }

        // The attempt goes up and each step's fields are cleared; a person's step goes back to Waiting.
        var moved = positions.Count == 1
            ? _parts.StepMoves.Moving(id, lead, StepEvent.Retry, startCommit: head)
            : _parts.StepMoves.MovingAll(
                id,
                positions
                    .Select(at => new StepMoveWrite { Position = at, Event = StepEvent.Retry, StartCommit = head })
                    .ToList());

        if (moved is null)
        {
            return PersonActionResult.Refused(
                "The run could not be moved back to the step, so it was not retried. What it "
                + "left is committed, and it can be retried again.");
        }

        events.Reopen(id);

        if (run.PullRequestNumber is { } number)
        {
            try
            {
                await pullRequests.ReopenAsync(run.Repository, number, _stopping.Token);
            }
            catch (Exception ex)
            {
                // GitHub may refuse because an interrupt left the draft open, which is not a
                // reason to stop a retry that has already made its move.
                logger.LogWarning(ex, "Run {RunId} could not reopen its pull request #{Number}", id, number);
            }
        }

        // A fresh run stands with only the steps before the ended one behind it, so the draft is
        // offered at the step before the ended one: a retry of the first pushed step opens none.
        await _parts.DraftPullRequests.KeepPullRequestCurrentAsync(id, position - 1, _stopping.Token);

        await reporter.ReportAsync(moved, RunMoment.Started, _stopping.Token);

        if (step.Performer == RunPerformer.Person)
        {
            logger.LogInformation("Run {RunId} was retried and waits again at {Step}.", id, step.Name);

            // No pass of this run will end to say so, and the retry may have ended a hold.
            StartWaitingRuns();

            return new PersonActionResult
            {
                Succeeded = true,
                Detail = $"The run was retried at {name}; it waits for an answer.",
            };
        }

        var next = _parts.Live.Begin(id, _stopping.Token);

        _parts.Walking.Launch(
            id,
            next,
            () => _parts.Walking.ContinueAsync(id, position, next, _stopping.Token),
            StartWaitingRuns,
            _stopping.Token);

        // Retrying the run that held the queue ends the hold, and the retried run takes a place
        // even when none is free: a retry never queues.
        StartWaitingRuns();

        logger.LogInformation(
            "Run {RunId} was retried at {Step} as attempt {Attempt}.", id, step.Name, attempt + 1);

        return new PersonActionResult
        {
            Succeeded = true,
            Detail = $"The run was retried at {name} as attempt {attempt + 1}.",
        };
    }

    public Task<PersonActionResult?> ResumeAsync(string id) =>
        WithWriterSlotAsync(id, () => ResumeHeldAsync(id));

    private async Task<PersonActionResult?> ResumeHeldAsync(string id)
    {
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        // Only a paused run is resumed: it is still live, so it is not retried, and any other
        // state is not resting.
        if (run.State is not RunState.Paused)
        {
            return PersonActionResult.Refused("This run is not paused, so there is nothing to resume.");
        }

        var position = run.Steps.ToList().FindIndex(step => step.State == RunStepState.Paused);

        if (position < 0)
        {
            return PersonActionResult.Refused("This run is not paused, so there is nothing to resume.");
        }

        // The decision goes back to waiting already reached, so its three choices are offered
        // again. No pass starts: the run kept its place while paused, and keeps it.
        if (_parts.StepMoves.Moving(id, position, StepEvent.Resume) is null)
        {
            return PersonActionResult.Refused("The run could not be moved back to its decision, so it was not resumed.");
        }

        logger.LogInformation("Run {RunId} was resumed and waits again at {Step}.", id, run.Steps[position].Name);

        // The run kept its place while paused, but the queue is still offered, because a hold
        // may have ended while it rested.
        StartWaitingRuns();

        return new PersonActionResult
        {
            Succeeded = true,
            Detail = $"The run was resumed at {Name(run.Steps[position])}; it waits for an answer.",
        };
    }

    /// <summary>
    /// Runs a person's action with the run's one-writer slot held, and gives it back after. Every
    /// button goes through here, so each says "busy" the same way and an unknown run is null.
    /// </summary>
    private async Task<PersonActionResult?> WithWriterSlotAsync(
        string id, Func<Task<PersonActionResult?>> act)
    {
        if (!_parts.Live.TryHoldWriter(id))
        {
            return BusyOrUnknown(id);
        }

        try
        {
            return await act();
        }
        finally
        {
            _parts.Live.ReleaseWriter(id);
        }
    }

    /// <summary>Null for a run that does not exist, so a press on one is a 404 rather than busy.</summary>
    private PersonActionResult? BusyOrUnknown(string id) =>
        runs.Find(id) is null ? null : PersonActionResult.Busy;

    /// <summary>
    /// Stops an end-of-run judge session and waits, up to LiveAttempts.UnwindWait, for the run's
    /// last pass to unwind. Null when it has; NotAtRest when it is still going.
    /// </summary>
    private async Task<PersonActionResult?> NotYetAtRestAsync(string id, CancellationToken stopWaiting)
    {
        await _parts.Live.StopJudgingAsync(id, stopWaiting, _stopping.Token);
        await _parts.Live.UnwoundAsync(id, stopWaiting, _stopping.Token);

        return _parts.Live.IsStopping(id) ? PersonActionResult.NotAtRest : null;
    }

    /// <summary>The step a run is sitting at when a person owes it an answer, or null.</summary>
    /// <remarks>
    /// The first step that has not succeeded, and only when a person performs it, it is still
    /// waiting, and the run has actually reached it. Every step starts waiting, so the moment it
    /// began waiting is what tells a gate the run has arrived at from one it has not walked to yet
    /// — without it, answering one gate would open the next one early. A run that failed after its
    /// gate is not waiting, and answering it then would be answering something already answered —
    /// retrying a failed run is a different card.
    /// </remarks>
    private static int? WaitingAt(Run run)
    {
        var position = run.CurrentPosition;

        return position is { } at
            && run.Steps[at] is
            {
                Performer: RunPerformer.Person,
                State: RunStepState.Waiting,
                StartedAt: not null,
            }
                ? at
                : null;
    }

    public Task<PersonActionResult?> MergeAsync(string id, CancellationToken stopWaiting = default) =>
        WithWriterSlotAsync(id, () => MergeHeldAsync(id, stopWaiting));

    /// <summary>The merge itself, with the run's one-writer slot already held by the caller.</summary>
    private async Task<PersonActionResult?> MergeHeldAsync(string id, CancellationToken stopWaiting)
    {
        if (runs.Find(id) is not { } run)
        {
            return null;
        }

        // A run whose pull request was never opened — it produced nothing, or its landing failed —
        // has nothing to merge. This is a request that does not apply rather than a failure, so it
        // comes back as a sentence instead of an exception.
        if (run.PullRequestNumber is not { } number)
        {
            return PersonActionResult.Refused("This run has no pull request, so there is nothing to merge.");
        }

        // A number alone is not enough to merge on: a run that failed after its draft opened still
        // carries one, pointing at the draft it closed. Only a finished run has a pull request that
        // is ready, so anything else is the same kind of request that does not apply — said in a
        // sentence rather than left for GitHub to refuse.
        if (run.State is not RunState.Finished)
        {
            return PersonActionResult.Refused("This run did not finish, so its pull request is not ready to merge.");
        }

        // Checked before merging, so the discard after the merge is never refused.
        if (await NotYetAtRestAsync(id, stopWaiting) is { } notResting)
        {
            return notResting;
        }

        // GitHub may have merged the pull request while the tool's own call gave up, so what GitHub
        // has is read first.
        PullRequestState state;

        try
        {
            state = await pullRequests.StateAsync(run.Repository, number, _stopping.Token);
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // The tool is stopping, not GitHub going quiet, so it goes up as it did before this read.
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not read the state of pull request #{Number} for run {RunId}", number, id);

            return PersonActionResult.Refused(
                "GitHub could not be asked whether the pull request is merged, so nothing was done. Try again.");
        }

        if (state is PullRequestState.Closed)
        {
            return PersonActionResult.Refused(
                "The pull request was closed on GitHub without being merged, so there is nothing to merge. Reopen it there, or discard the run.");
        }

        if (state is PullRequestState.Open)
        {
            // The one irreversible act, and the only thing here allowed to fail loudly: if GitHub
            // refuses, the run is left exactly as it was, pull request open and all. Tied to the tool
            // stopping rather than to the caller, because a browser that hangs up mid-merge must not
            // cancel a merge GitHub may already have done — that would leave the card unmoved and the
            // run uncleared, with the pull request closed as merged.
            //
            // A refusal for a conflict is the one the person can act on, so it is said in a sentence
            // about the conflict rather than left as gh's own command-line wording (#167). Every other
            // refusal is still thrown. gh says "is not mergeable: …" for a missing review or a branch
            // behind its base too, so only the ending it gives a conflict is matched.
            try
            {
                await pullRequests.MergeAsync(run.Repository, number, _stopping.Token);
            }
            catch (GitHubCliException ex) when (
                ex.Message.Contains("merge commit cannot be cleanly created", StringComparison.OrdinalIgnoreCase))
            {
                logger.LogInformation(
                    "Run {RunId} could not merge pull request #{Number}: it conflicts with {Base}.",
                    id, number, run.BaseBranch);

                return PersonActionResult.Refused(
                    $"GitHub cannot merge this pull request because it conflicts with {run.BaseBranch}.");
            }
        }

        // Told while the run still exists, because the reporter reads the run to find its card.
        // Unmapped by default like every other moment, so a tool nobody configured moves nothing.
        // A missing picked branch refuses only the move; the answer is carried out as the notice.
        var notice = await reporter.ReportAsync(run, RunMoment.PullRequestMerged, _stopping.Token);

        // The work is on the base branch now, and the run has nothing left to look at, so it and
        // its working copy go. Discard's undo is skipped: what it would undo is what was just merged.
        // Its result is ignored: the writer is held here, and the run was already seen to have ended
        // and stopped, so the discard cannot refuse.
        await DiscardHeldAsync(id, undoPublished: false);

        logger.LogInformation("Run {RunId} merged pull request #{Number} and was discarded.", id, number);

        return new PersonActionResult
        {
            Succeeded = true,
            Detail = $"Merged pull request #{number} and cleared the run away.",
            Notice = notice,
        };
    }

    /// <summary>
    /// Ends every run a restart left mid-step or between two steps, as interrupted.
    /// </summary>
    /// <remarks>
    /// The step the run is sitting at is ended when the tool or an agent performs it: one that was
    /// running, or one that never began because the process ended first (<c>STEP_MOVES_SPEC.md</c>
    /// §4, C2 and C4). It does not start by itself, so no agent spends money unattended, and a
    /// person resumes it. A step a person performs is left waiting and marked reached, so it can be
    /// answered — nothing was lost when the tool stopped. The project board is never told: moving a
    /// card backwards because a machine was switched off is worse than leaving it where its owner
    /// put it. Every stored run's transcript is closed regardless, or a tab that opens a finished
    /// run's transcript after a restart waits forever for an end that will now never arrive.
    /// <para>
    /// A queued run is left alone, and its transcript is not closed: a closed stream drops every
    /// later event, so the run's transcript would stay empty once it starts. It still waits after
    /// the restart, and starts here if there is room and nothing holds the queue (#200). A paused
    /// run is left paused, still holding its place, as is a run waiting for a person.
    /// </para>
    /// </remarks>
    public async Task EndInterruptedRunsAsync(CancellationToken cancellationToken = default)
    {
        await _parts.Restart.VisitAsync(cancellationToken);

        // Not awaited: the tool serves nothing until this returns, and a slow GitHub must not hold
        // the start. Tracked so a test can wait on what it reaches.
        foreach (var run in runs.All())
        {
            if (run.PullRequestNumber is not null && RunBlockState.Of(run) == "interrupted")
            {
                _parts.Live.Track(run.Id, _parts.DraftPullRequests.RebuildIfInterruptedAsync(run.Id, _stopping.Token));
            }
        }

        StartWaitingRuns();
    }

    internal static string Name(RunStep step) => step.Name.ToLowerInvariant();

    /// <summary>
    /// The commit the round ended on: the later reviewer's when it recorded one, otherwise the
    /// earlier reviewer's, and the commit both started from when neither did.
    /// </summary>
    private static string? RoundLastCommit(Run run, (int First, int Second) pair) =>
        new[] { pair.Second, pair.First }
            .Select(position => run.Steps[position].Commit)
            .FirstOrDefault(commit => commit is { Length: > 0 })
        ?? run.Steps[pair.Second].StartCommit
        ?? run.Steps[pair.First].StartCommit;

    public void Dispose()
    {
        // Cancelled and deliberately never disposed. A run mid-step unwinds after this returns and
        // still reads _stopping.Token on its way out, which throws on a disposed source (#160). A
        // source with no timer and no linked tokens holds nothing that needs freeing. No run's own
        // source is disposed here either, for the same reason: each goes once its work is at rest.
        _parts.Queueing.Dispose();
        _stopping.Cancel();
    }
}
