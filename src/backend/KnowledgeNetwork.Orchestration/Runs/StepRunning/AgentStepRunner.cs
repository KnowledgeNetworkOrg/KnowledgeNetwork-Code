using System.Security;
using System.Text.RegularExpressions;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.LiveUpdates;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Runs.StepRunning;

/// <summary>What one agent step amounted to.</summary>
public sealed record AgentStepResult
{
    public required bool Succeeded { get; init; }

    /// <summary>
    /// One sentence a person can read without opening anything. This is what the board shows.
    /// </summary>
    public required string Detail { get; init; }

    /// <summary>The commit this step ended in, when it managed to write one.</summary>
    public string? Commit { get; init; }

    /// <summary>The agent's own id for this conversation, when it announced one.</summary>
    public string? SessionId { get; init; }

    /// <summary>What the agent actually ran with: its program and version, model and effort.</summary>
    public StepRanWith? RanWith { get; init; }

    public AgentOutcome Outcome { get; init; }

    /// <summary>
    /// What a Review step's reviewer gave as its verdict. Null for every other kind, and for a
    /// review that gave no verdict.
    /// </summary>
    /// <remarks>
    /// Handed back rather than left in the step's sentence, because the review loop decides by it
    /// (ADR-008): a REVISE goes round again, and anything else lets the run move on.
    /// </remarks>
    public ReviewVerdict? Verdict { get; init; }

    /// <summary>
    /// What a Check step's agent said: PASS, FAIL or BLOCKED. Null for every other kind, for a
    /// check that said none of the three, and for an agent that did not finish.
    /// </summary>
    /// <remarks>
    /// Handed back because the Check loop decides by it (ADR-008): a FAIL goes round, a Fix and
    /// another Check; once the loop has no rounds left, or the check says BLOCKED, it stops at a
    /// Decide step. A check with no verdict fails the run at once, since running it again would not
    /// change anything.
    /// </remarks>
    public CheckVerdict? CheckVerdict { get; init; }

    /// <summary>
    /// A question the step raised by ending its reply with a <c>FLAG:</c> line, or null when it did
    /// not. Carries the category the reply named (an unknown one read as <c>ambiguous</c>) and the
    /// one question it asked. Reported for a Review or a Fix; only the review loop turns it into a
    /// decision (<see cref="LoopRules"/>).
    /// </summary>
    public Flag? Flag { get; init; }

    /// <summary>
    /// Whether a repeat review marked one of its Must fix findings with <c>(again)</c>, saying it
    /// repeats a finding that was under Must fix earlier in the review thread it was handed (#212,
    /// #309): one that was only under Optional before is new, not a repeat. Another round
    /// will not change it, so the coordinator asks the person rather than sending the loop round.
    /// </summary>
    public bool HadNoProgress { get; init; }

    /// <summary>
    /// The locked files this step's commit changed, which a person must allow or drop before the run
    /// goes on (ADR-010, addendum of 2026-10-13). Empty when it changed none.
    /// </summary>
    public IReadOnlyList<string> Held { get; init; } = [];

    /// <summary>
    /// The files a Review or a Check left in the working copy besides its record and words, which
    /// were committed apart from it (ADR-013 §5). Empty for every other step and for one that left
    /// nothing.
    /// </summary>
    public IReadOnlyList<string> FilesCommittedApart { get; init; } = [];
}

/// <summary>The fixed list a FLAG line may name, decided now because extending it is the costly part.</summary>
public static class FlagCategories
{
    /// <summary>The categories, in the order the prompt lists them.</summary>
    public static readonly string[] Names =
        ["conflict", "scope", "ambiguous", "test-contract", "adr", "risky", "unverifiable"];

    /// <summary>
    /// The category a reply named, or <c>ambiguous</c> when it named none of these.
    /// </summary>
    public static string Read(string category) =>
        Array.Find(Names, name => string.Equals(name, category, StringComparison.OrdinalIgnoreCase))
        ?? "ambiguous";
}

/// <summary>A question a reviewer or a fixer raised in its reply, read line by line off the reply.</summary>
public sealed record Flag
{
    public required string Category { get; init; }

    public required string Question { get; init; }
}

/// <summary>The three answers a check may give.</summary>
public enum CheckVerdict
{
    /// <summary>The build and the tests it ran both succeeded.</summary>
    Pass,

    /// <summary>The build or a test failed.</summary>
    Fail,

    /// <summary>
    /// Something outside the change stopped the build or the tests: the machine, a missing tool or
    /// SDK, the network. No fix is tried, because the agent cannot fix the machine.
    /// </summary>
    Blocked,
}

/// <summary>The three answers a reviewer may give, in the order the prompt lists them.</summary>
public enum ReviewVerdict
{
    /// <summary>No Must fix finding.</summary>
    Pass,

    /// <summary>Only Optional findings worth reading.</summary>
    Minor,

    /// <summary>At least one Must fix finding.</summary>
    Revise,
}

/// <summary>Performs one agent step of kind plan, edit, check or review.</summary>
public interface IAgentStepRunner
{
    /// <param name="position">
    /// Where the step sits in the run, counted from 0. The step is read from there, and its
    /// <em>kind</em> chooses the prompt; its events and commit are labelled with the position,
    /// because two steps can share a name.
    /// </param>
    /// <param name="cancellationToken">Ends the agent: a person's cancel or the application stopping.</param>
    /// <param name="stoppingToken">
    /// The only token the step's commit and push see. A git process cut off part-way keeps running
    /// and holds the index lock, so a cancel lets the step finish recording.
    /// </param>
    Task<AgentStepResult> RunAsync(
        Run run,
        int position,
        TaskBrief brief,
        CancellationToken cancellationToken = default,
        CancellationToken stoppingToken = default);

    /// <summary>
    /// Records a cancel at a step: commits whatever the agent left in the working copy, with the
    /// step marked cancelled, and pushes it.
    /// </summary>
    /// <remarks>
    /// Called once the agent's process is gone and before the run's row records the cancel.
    /// Nothing an attempt did is thrown away (<c>ADR-003-steps-pushed-and-runs-resumed.md</c>), so
    /// a later retry starts from this commit. <b>Never throws</b> for a commit or a push that
    /// failed: those are logged, and a cancel is a cancel whether or not its commit could be
    /// written.
    /// </remarks>
    /// <returns>The commit, or null when there was no working copy or it could not be written.</returns>
    Task<string?> RecordCancelAsync(Run run, int position, CancellationToken cancellationToken = default);
}

/// <summary>
/// Runs an agent against a card and records what it did as a commit.
/// </summary>
/// <remarks>
/// The agent's kinds of step differ in two things only: the prompt they send, and what they do with
/// the working copy afterwards. Everything else — launching under the locked-down configuration,
/// following the stream, writing the commit and its trailers, turning the outcome into a sentence
/// somebody can read — is shared, which is why they live in one class rather than three.
/// </remarks>
public sealed class AgentStepRunner(
    IAgentHarnessRegistry agents,
    IStepCommits commits,
    IRunRecordFile record,
    IRunEventHub events,
    ILogger<AgentStepRunner> logger,
    IStepCosts? costs = null,
    IOptions<DiagnosticsOptions>? diagnostics = null,
    IBaseMerge? baseMerge = null,
    ILockedFilesGuard? lockedFiles = null) : IAgentStepRunner
{
    public async Task<AgentStepResult> RunAsync(
        Run run,
        int position,
        TaskBrief brief,
        CancellationToken cancellationToken = default,
        CancellationToken stoppingToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(position, run.Steps.Count);

        var step = run.Steps[position];
        var agent = agents.Get(step.Agent ?? run.Agent);

        if (run.Directory is not { } directory)
        {
            return new AgentStepResult
            {
                Succeeded = false,
                Detail = "There is no working copy to run in.",
                Outcome = AgentOutcome.CouldNotRun,
            };
        }

        var stepBase = await commits.HeadAsync(directory, cancellationToken);

        // The nearest earlier agent step decides which prompt an Edit step gets: directly after a
        // Review it answers the review, directly after a Check it fixes what the check found, and
        // anywhere else it is an ordinary change. The same value decides the judgement below, so
        // the prompt and the rule that judges it cannot disagree. Only a fix answering a review
        // raises a flag. Either fix may change nothing if it says why (#477): a review's finding
        // may need no change, and a check may fail on a flaky test or on a failure the card may not
        // touch. The check loop puts a Check after every fix it adds, and a real failure fails that
        // Check again. A Resolve is an Edit too but answers a merge, never a review or a check. See
        // <see cref="AnsweredBy"/> for why a fix that raised a flag and was continued from is still
        // read as answering its review rather than the flagging fix that now sits before it.
        var afterAgentStep = AnsweredBy(run, position)?.Step.Kind;
        var usesFix = step.Kind == RunStepKind.Edit && afterAgentStep == RunStepKind.Review;
        var mayChangeNothing = step.Kind == RunStepKind.Edit
            && !LoopRules.IsResolve(step)
            && afterAgentStep is RunStepKind.Review or RunStepKind.Check;

        // A repeat review is one the review loop inserted, so it has an earlier review in its own
        // thread to repeat. A workflow Review starts a thread of its own (ADR-008, addendum of
        // 2026-09-30), so whatever it marks with (again) has nothing before it in that thread.
        var reviewBefore = step.Origin == RunStepOrigin.ReviewLoop;

        // A Resolve is an Edit the Land loop inserted: the base branch is merged in here, and the
        // agent is handed the files it conflicted in. A base that now merges cleanly needs no
        // agent at all, and its merge is still committed.
        var isResolve = LoopRules.IsResolve(step);
        IReadOnlyList<string>? conflicted = null;

        if (isResolve && baseMerge is null)
        {
            return new AgentStepResult
            {
                Succeeded = false,
                Detail = "This step needs the base merge, which was not available.",
                Outcome = AgentOutcome.CouldNotRun,
            };
        }

        Watched watched;

        try
        {
            if (isResolve)
            {
                conflicted = await baseMerge!.StartAsync(run, cancellationToken);

                if (conflicted.Count == 0)
                {
                    return await CommitCleanMergeAsync(run, position, step, stepBase, directory, stoppingToken);
                }
            }

            var (prompt, nothingToAnswer) = await PromptAsync(
                run, position, brief, directory, afterAgentStep, cancellationToken, conflicted);

            // A fix exists to answer a review or a check, so one that left no words leaves it nothing
            // to do. Sending the agent anyway would make a step that cannot be judged: it has nothing
            // to fix, and "changed nothing" would read as success while every finding stands. The run
            // stops here instead, with a sentence saying why, and a person decides what happens next.
            // Since #196 a Review or Check that loses its words fails itself, so this is only a guard.
            if (nothingToAnswer)
            {
                var answered = afterAgentStep == RunStepKind.Check ? "check" : "review";

                return new AgentStepResult
                {
                    Succeeded = false,
                    Detail = $"The {answered} this step answers left no words, so there was nothing to fix."
                        + " This step did not run.",
                    Outcome = AgentOutcome.CouldNotRun,
                };
            }

            watched = await WatchAsync(agent, run.Id, position, step.Name, directory, prompt, step.Model, cancellationToken);
        }
        catch (GitCommandException ex) when (isResolve)
        {
            logger.LogWarning(ex, "Run {RunId} could not merge the base into its Resolve step", run.Id);

            await baseMerge!.AbortAsync(directory, CancellationToken.None);

            return new AgentStepResult
            {
                Succeeded = false,
                Detail = ex.Explanation,
                Outcome = AgentOutcome.CouldNotRun,
            };
        }
        catch
        {
            // A merge left open would be swept into the next commit of any step and become a merge
            // of its own, so whatever is still open is closed first. A token that is not cancelled
            // is used, so a person's cancel cannot leave a half-merge behind either.
            if (isResolve)
            {
                await baseMerge!.AbortAsync(directory, CancellationToken.None);
            }

            throw;
        }

        // Asked for once and used twice: the commit's Agent trailer and the step's own record of what
        // it ran with say the same words.
        var description = await agent.DescribeAsync(stoppingToken);

        var ranWith = new StepRanWith
        {
            Program = description,
            Model = watched.Model ?? step.Model,
            Effort = agent.Effort,
        };

        // A step that failed, timed out or ran out of allowance still spent (#197).
        if (diagnostics?.Value.RecordRunActivity == true
            && costs is not null
            && watched.Outcome != AgentOutcome.CouldNotRun)
        {
            RecordCost(run, position, step, ranWith, watched);
        }

        var touchedFiles = await commits.AnythingChangedAsync(directory, stoppingToken);

        // The step's own words, written after the question above and before the commit below:
        // written any earlier they would look like a change the agent made, and written any later
        // there would be no commit to carry them. The file is also staged with the commit, the way
        // the record is.
        var wordsFile = StepFiles.PathOf(run, step.Id, step with { RanWith = ranWith });

        var wroteWords = await WriteWordsAsync(run, wordsFile, watched.Message, directory, stoppingToken);

        var judged = Judge(step.Kind, watched, touchedFiles, mayChangeNothing);

        // A Resolve that finished with a marker left fails, as an ordinary Edit that changed
        // nothing fails, and its merge is undone so no half-resolved merge is ever committed. Every
        // other way the agent can stop leaves the merge open too, so it is undone before the step
        // ends — a retry then runs the Resolve again from a fresh merge.
        if (isResolve)
        {
            if (watched.Outcome == AgentOutcome.Succeeded)
            {
                var left = baseMerge!.MarkersIn(directory, conflicted!);

                if (left.Count > 0)
                {
                    await baseMerge.AbortAsync(directory, stoppingToken);

                    judged = new Verdict(false, true, $"the agent left conflict markers in {FilesNamed(left)}");
                }
            }
            else
            {
                await baseMerge!.AbortAsync(directory, stoppingToken);
            }
        }

        // A Review or a Check hands its words to the next step, so losing the file fails it: the
        // failure is charged to the step that lost them, and an ordinary retry re-runs that step.
        var wordsLost = !wroteWords && step.Kind is RunStepKind.Review or RunStepKind.Check;

        var verdict = wordsLost ? judged with { Succeeded = false } : judged;

        // Only an agent that finished has a verdict: one that crashed or timed out after printing
        // FAIL fails the run outright rather than going round the Check loop. A Check whose words
        // were lost has none either, so the loop does not send it round.
        var checkVerdict = !wordsLost && step.Kind == RunStepKind.Check && watched.Outcome == AgentOutcome.Succeeded
            ? CheckVerdictOf(watched.Message)
            : null;

        // The run handed over carries this step already marked with its outcome, built here from
        // the verdict rather than read back from the store, so the page shows the step being
        // committed as succeeded, fix requested, failed, or interrupted when the allowance ran out,
        // rather than still running. Which ending is fix requested is the check loop's to say, the
        // same as when the coordinator moves the step.
        var outcome = verdict.Succeeded ? RunStepState.Succeeded
            : LoopRules.EndsAsFixRequested(step, checkVerdict) ? RunStepState.FixRequested
            : watched.Outcome == AgentOutcome.OutOfAllowance ? RunStepState.Interrupted
            : RunStepState.Failed;

        // The record is written after the question above and before the commit below, and the order
        // is not optional: written any earlier, the file would be a change in the working copy, and
        // the tool would believe the agent had edited something when it had not.
        var recordDetail = outcome is not (RunStepState.Succeeded or RunStepState.FixRequested)
            ? Explain(step, watched, judged, checkVerdict, DiffSize.Nothing, commit: null, changedNothing: false, answersReview: false)
                + (wordsLost
                    ? " Its words could not be written to its file, so no later step could read them."
                    : "")
            : null;

        await record.WriteAsync(
            Marked(run, position, outcome, ranWith, recordDetail),
            directory,
            stoppingToken);

        IReadOnlyList<string> held = verdict.StageEverything
            ? await HeldAsync(run, brief, directory, stoppingToken)
            : [];

        var commit = await RecordAsync(
            description, run, position, step, stepBase, watched, verdict, checkVerdict, wordsFile, directory, held, stoppingToken);

        // A Review or a Check was told only to read, so anything else it left behind is committed
        // apart rather than swept into the next step's commit (ADR-013 §5). The commit apart becomes
        // this step's recorded commit, which is what Drop reads the held files back from.
        IReadOnlyList<string> filesCommittedApart = [];

        if (commit is not null && step.Kind is RunStepKind.Review or RunStepKind.Check)
        {
            (commit, held, filesCommittedApart) = await CommitApartAsync(
                run, position, step, stepBase, directory, brief, watched, verdict, description,
                commit, held, stoppingToken);
        }

        // A lost commit leaves a Review's or a Check's words nowhere the next step can read them,
        // and nothing is committed, so there is nothing on the branch to correct.
        var unsealed = commit is null && step.Kind is RunStepKind.Review or RunStepKind.Check;
        var succeeded = verdict.Succeeded && !unsealed;

        // The push happens whether the step succeeded or failed, so the branch on GitHub is never
        // more than one step behind the working copy. A step whose commit could not be written has
        // nothing to push, and a push that fails does not fail the step — it is only logged, inside
        // the push method itself, and the next push carries what this one could not. A commit that
        // holds locked files waits for the person: the push of their answer carries it.
        if (commit is not null && held.Count == 0 && run.Branch is { Length: > 0 } branch)
        {
            await commits.PushAsync(directory, branch, stoppingToken);
        }

        var size = commit is null
            ? DiffSize.Nothing
            : await commits.MeasureAsync(directory, stepBase, commit, stoppingToken);

        var detail = Explain(step, watched, judged, checkVerdict, size, commit, mayChangeNothing && !touchedFiles, usesFix);

        // The words file is the handover, so losing it is part of what happened rather than only a
        // log line: the board's sentence is the one place a person looks mid-run.
        if (wordsLost)
        {
            detail += " Its words could not be written to its file, so no later step could read them.";
        }
        else if (unsealed)
        {
            detail += " Its words could not be sealed by a commit, so no later step could read them.";
        }
        else if (!wroteWords)
        {
            detail += " Its words could not be written to its file.";
        }

        if (commit is null)
        {
            held = [];
        }

        return new AgentStepResult
        {
            Succeeded = succeeded,
            Held = held,
            FilesCommittedApart = filesCommittedApart,
            Detail = detail,
            Commit = commit,
            SessionId = watched.SessionId,
            RanWith = ranWith,
            Outcome = watched.Outcome,
            Verdict = step.Kind == RunStepKind.Review && succeeded
                ? ReviewReply.VerdictOf(watched.Message)
                : null,
            CheckVerdict = unsealed ? null : checkVerdict,
            Flag = (step.Kind == RunStepKind.Review || usesFix) && succeeded
                ? FlagOf(watched.Message)
                : null,
            HadNoProgress = step.Kind == RunStepKind.Review && succeeded && reviewBefore
                && NoProgressIn(watched.Message),
        };
    }

    /// <summary>
    /// The run as it stands the instant before its commit is written: this step ended, with the
    /// outcome the verdict gave it, or fix requested when it is a Check the loop will send round.
    /// </summary>
    /// <remarks>
    /// Without the commit, which is the one about to carry this very file. Only a step that ends the
    /// run gets its sentence here, built without the commit; any other step's comes from the next
    /// step's rebuild.
    /// </remarks>
    private static Run Marked(
        Run run,
        int position,
        RunStepState outcome,
        StepRanWith ranWith,
        string? detail = null) =>
        run.WithStep(position, step => step with
        {
            State = outcome,
            FinishedAt = DateTimeOffset.UtcNow,
            RanWith = ranWith,
            Detail = detail ?? step.Detail,
        });

    /// <summary>
    /// The prompt this step sends, gathering the material it needs out of git.
    /// </summary>
    /// <remarks>
    /// Everything a step is handed came from a file out of a commit, so a run restarted between two
    /// steps reads the same words as one that never stopped. A Review step is handed the plan — the
    /// most recent earlier Plan step's file — and the whole change as a diff from the commit the run
    /// started on. A Check step is handed the same plan, so it can run the plan's own proof (#219).
    /// An Edit step directly after a Review answers it, handed the review as the
    /// previous step's words and the same plan — or, when that review left no words, nothing at
    /// all, which the caller turns into a stopped run rather than a prompt. An Edit step directly
    /// after a Check is handed that check's words, and is stopped the same way when there are none.
    /// A Review or Fix the review loop inserted is also handed the loop's earlier rounds, and a
    /// Review the workflow wrote the nearest earlier Review.
    /// Every other step is handed the nearest earlier agent step's file, and nothing when there is
    /// none. Every step, whatever its kind, is also handed what the person said at the nearest
    /// earlier gate, in a slot of its own: the agent step's slot is labelled as the plan for an
    /// Edit, so the answer put there would replace the plan rather than sit beside it.
    /// </remarks>
    /// <returns>
    /// The prompt, and whether this step answers a review or a check that left no words for it to
    /// answer.
    /// </returns>
    private async Task<(string Prompt, bool NothingToAnswer)> PromptAsync(
        Run run,
        int position,
        TaskBrief brief,
        string directory,
        RunStepKind? afterAgentStep,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? conflicted = null)
    {
        var step = run.Steps[position];

        // The nearest earlier agent step, except that a Fix answering a review skips an added Fix
        // between them (see <see cref="AnsweredBy"/>). A person's step is not searched for here on
        // purpose; it has its own lookup below. A plan step is handed no agent step's words, so it
        // does not even ask.
        var handed = AnsweredBy(run, position);

        // #99's lookup, one performer over: the nearest earlier step a person performed whose answer
        // is still their latest word. Only that gate's answer is handed on as the person's answer,
        // never an older gate's beside it or in its place. An older decision in the review loop is
        // still in the thread, labelled as what was said then.
        var (gate, answer) = await LatestPersonWordAsync(run, position, directory, cancellationToken);

        // A Resolve is handed the files the base merge conflicted in and nothing else: it resolves
        // conflicts, it does not answer a review or fix a check.
        if (conflicted is not null)
        {
            return (
                AgentPrompts.For(step.Kind, brief, new AgentPrompts.PromptInput(
                    "",
                    AfterAgentStep: afterAgentStep,
                    Answer: answer,
                    Conflicted: conflicted)),
                false);
        }

        var previous = "";

        if (step.Kind != RunStepKind.Plan && handed is { } previousStep)
        {
            previous = previousStep.Step.Commit is { Length: > 0 }
                ? await WordsOfAsync(run, previousStep.Step, directory, cancellationToken)
                : "";
        }

        // An ordinary step takes the words as they are. A fix never sees the placeholder: when the
        // review it answers left nothing behind, the caller stops the run rather than sending it.
        var handedOver = previous.Length > 0 ? previous : "(No words from the step before this one.)";

        var answeringReview = step.Kind == RunStepKind.Edit && afterAgentStep == RunStepKind.Review;

        if (step.Kind == RunStepKind.Edit && afterAgentStep == RunStepKind.Check)
        {
            return (
                AgentPrompts.For(
                    step.Kind,
                    brief,
                    new AgentPrompts.PromptInput(handedOver, AfterAgentStep: afterAgentStep, Answer: answer)),
                previous.Length == 0);
        }

        // A Check is handed the plan so it can run the plan's own proof, not only the build and
        // suite (#219). It is still an ordinary lookup, so a run restarted before it reads the same
        // words.
        if (step.Kind == RunStepKind.Check)
        {
            var checkPlan = await PlanAsync(run, position, directory, cancellationToken);

            return (
                AgentPrompts.For(
                    step.Kind,
                    brief,
                    new AgentPrompts.PromptInput(
                        previous,
                        checkPlan.Length > 0 ? checkPlan : "(No plan was recorded for this run.)",
                        AfterAgentStep: afterAgentStep,
                        Answer: answer)),
                false);
        }

        if (step.Kind != RunStepKind.Review && !answeringReview)
        {
            return (
                AgentPrompts.For(
                    step.Kind,
                    brief,
                    new AgentPrompts.PromptInput(previous, AfterAgentStep: afterAgentStep, Answer: answer)),
                false);
        }

        var plan = await PlanAsync(run, position, directory, cancellationToken);

        // The loop's earlier rounds. The step handed over as the previous step's words, and the
        // gate's answer, already travel under headings of their own, and carrying the same text
        // twice would pay for it twice and describe it two contradictory ways.
        var thread = await ThreadAsync(
            run,
            position,
            handed?.Position,
            answer.Length > 0 ? gate?.Position : null,
            directory,
            cancellationToken);

        if (answeringReview)
        {
            return (
                AgentPrompts.For(step.Kind, brief, new AgentPrompts.PromptInput(
                    handedOver,
                    plan.Length > 0 ? plan : "(No plan was recorded for this run.)",
                    AfterAgentStep: afterAgentStep,
                    Thread: thread,
                    Answer: answer)),
                previous.Length == 0);
        }

        var change = run.BaseCommit is { } started
            ? await commits.DiffAsync(directory, started, cancellationToken)
            : null;

        return (
            AgentPrompts.For(step.Kind, brief, new AgentPrompts.PromptInput(
                handedOver,
                plan.Length > 0 ? plan : "(No plan was recorded for this run.)",
                change switch
                {
                    null => "(The commit this run started from is unknown, so the change could not be"
                        + " listed — read the working copy directly.)",
                    "" => "(Nothing has changed since this run started.)",
                    _ => change,
                },
                afterAgentStep,
                thread,
                answer)),
            false);
    }

    /// <summary>
    /// The earlier steps of the review loop this step belongs to, oldest first, each labelled and
    /// read out of the commit that sealed it (#212). Empty when there are none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A step the review loop added walks back through the steps the loop added before it — every
    /// Fix, Review and decision — and stops at the first step it did not, which is taken too when
    /// it is the Review that started the loop. A step the workflow wrote is no round of any loop,
    /// so the walk does not start, and the next loop down a list a person wrote begins a thread of
    /// its own.
    /// </para>
    /// <para>
    /// A Review the workflow wrote is handed the nearest earlier Review instead, as it always was,
    /// so a list a person wrote with two Reviews in it still has its second restate the first. As
    /// before, a Review that left no commit is not handed at all.
    /// </para>
    /// <para>
    /// A thread of nothing but a decision says nothing new: its answer, if any, is handed above,
    /// and a step that runs at all was continued. It is handed as no thread at all, so the loop's
    /// first Fix after a decision on the workflow's own review keeps the first round's prompt.
    /// </para>
    /// <para>
    /// Every step stays a fresh session (ADR-008 §5–6): this is a file the tool assembles from the
    /// run's sealed files, final replies only, never a session carried on.
    /// </para>
    /// </remarks>
    /// <param name="handed">The step whose words this step is handed as the previous step's; left out.</param>
    /// <param name="gate">The gate whose answer this step is handed; its words are not repeated.</param>
    private async Task<IReadOnlyList<AgentPrompts.ThreadEntry>> ThreadAsync(
        Run run,
        int position,
        int? handed,
        int? gate,
        string directory,
        CancellationToken cancellationToken)
    {
        var step = run.Steps[position];
        var earlier = new List<(int Position, RunStep Step)>();

        if (step.Origin == RunStepOrigin.ReviewLoop)
        {
            var walk = position - 1;

            // A locked-files decision between two of the loop's steps is not part of the thread.
            for (; walk >= 0 && run.Steps[walk].Origin is RunStepOrigin.ReviewLoop or RunStepOrigin.LockedFiles; walk--)
            {
                if (run.Steps[walk].Origin == RunStepOrigin.ReviewLoop)
                {
                    earlier.Insert(0, (walk, run.Steps[walk]));
                }
            }

            if (walk >= 0 && run.Steps[walk].Kind == RunStepKind.Review)
            {
                earlier.Insert(0, (walk, run.Steps[walk]));
            }
        }
        else if (step.Kind == RunStepKind.Review
            && LastBefore(run, position, before => before.Kind == RunStepKind.Review) is { } reviewed
            && reviewed.Step.Commit is { Length: > 0 })
        {
            earlier.Add(reviewed);
        }

        var entries = earlier.Where(entry => entry.Position != handed).ToList();

        if (entries.All(entry => entry.Step.Performer == RunPerformer.Person))
        {
            return [];
        }

        var thread = new List<AgentPrompts.ThreadEntry>();
        var pauses = LoopRules.PausesOf(run);

        foreach (var (at, said) in entries)
        {
            thread.Add(new AgentPrompts.ThreadEntry(
                LabelOf(said, pauses.FirstOrDefault(pause => pause.Position == at)?.Answer),
                at == gate
                    ? "(Handed to you above, as the person's answer.)"
                    : await ThreadWordsAsync(run, at, said, directory, cancellationToken)));
        }

        return thread;
    }

    /// <summary>Which step of the loop an entry in the thread was, as the agent reads it.</summary>
    private static string LabelOf(RunStep step, DecideAnswer? answer) => step switch
    {
        { Kind: RunStepKind.Approve } =>
            $"Decision after round {step.Round ?? 0}"
            + answer switch
            {
                DecideAnswer.ContinueWithFeedback => ": the person chose Continue with feedback",
                DecideAnswer.ContinueWithoutResolution => ": the person chose Continue without resolution",
                _ => "",
            },
        { Origin: RunStepOrigin.Workflow, Kind: RunStepKind.Review } => "Review, round 0 (the workflow's own)",
        { Kind: RunStepKind.Review } => $"Review, round {step.Round ?? 0}",
        { Kind: RunStepKind.Edit } => $"Fix, round {step.Round ?? 0}",
        _ => $"{step.Kind}, round {step.Round ?? 0}",
    };

    /// <summary>
    /// An earlier step's words for the thread, or one sentence saying why there are none.
    /// </summary>
    /// <remarks>
    /// <b>Never throws</b>, except when the step is being cancelled: reading never blocks a step
    /// (#153), and a thread missing one entry's words is still worth handing on.
    /// <para>
    /// A file that is not in its commit reads as nothing rather than throwing
    /// (<see cref="IStepCommits.FileAsync"/>). An agent's file is never empty — a silent agent's
    /// says so — so nothing from one is a lost file, logged and named as one. A person may answer
    /// with nothing, so nothing from a decision is their answer.
    /// </para>
    /// </remarks>
    private async Task<string> ThreadWordsAsync(
        Run run,
        int position,
        RunStep step,
        string directory,
        CancellationToken cancellationToken)
    {
        if (step.Commit is not { Length: > 0 })
        {
            return "(This step left no words.)";
        }

        try
        {
            var words = await WordsOfAsync(run, step, directory, cancellationToken);

            if (words.Length > 0)
            {
                return words;
            }

            if (step.Performer == RunPerformer.Person)
            {
                return "(The person gave no words.)";
            }

            return Unreadable(null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Unreadable(ex);
        }

        string Unreadable(Exception? ex)
        {
            logger.LogWarning(
                ex,
                "Run {RunId} could not read {Step}'s words for the review thread; it is handed on without them",
                run.Id,
                step.Name);

            return "(Its words could not be read.)";
        }
    }

    /// <summary>
    /// The nearest earlier step that matches, with its position, or null when there is none.
    /// </summary>
    /// <remarks>
    /// The position travels with the step because the position, not the name, is what identifies a
    /// step — two steps in one run can share a name (ADR-004) — and it is half of the step's file
    /// name.
    /// </remarks>
    private static (int Position, RunStep Step)? LastBefore(
        Run run,
        int position,
        Func<RunStep, bool> matches)
    {
        for (var earlier = position - 1; earlier >= 0; earlier--)
        {
            if (matches(run.Steps[earlier]))
            {
                return (earlier, run.Steps[earlier]);
            }
        }

        return null;
    }

    /// <summary>
    /// The most recent earlier Plan step's words, read out of the commit that sealed its file, or
    /// nothing when there is no such plan or its commit could not be written. An older plan is not
    /// this run's plan, and its words would be presented as though it were.
    /// </summary>
    /// <remarks>
    /// Shared by a Review, a Fix and a Check: all three judge or run the change against the plan,
    /// and all three must read the same one. A Check is handed it so it can run the plan's own
    /// proof (#219); a Review and a Fix always were.
    /// </remarks>
    private async Task<string> PlanAsync(
        Run run,
        int position,
        string directory,
        CancellationToken cancellationToken)
    {
        if (LastBefore(run, position, earlier => earlier.Kind == RunStepKind.Plan) is not { } planned)
        {
            return "";
        }

        return planned.Step.Commit is { Length: > 0 }
            ? await WordsOfAsync(run, planned.Step, directory, cancellationToken)
            : "";
    }

    /// <summary>
    /// The earlier agent step an Edit step answers, and the one whose words it is handed. For every
    /// other kind this is simply the nearest earlier agent step.
    /// </summary>
    /// <remarks>
    /// Normally a fix sits directly after the Review it answers, so the nearest earlier agent step
    /// <em>is</em> the Review. A Fix that raised a flag and was continued from breaks that:
    /// the new Fix is inserted after the flagging Fix, so the nearest earlier agent step is that
    /// Fix — itself a Fix, an Edit the review loop added — while the Review the new Fix must still
    /// answer, and whose Must fix findings it must still be handed, sits one step further back. Only
    /// an added Fix is skipped for that reason: a workflow Edit is never skipped, so a workflow Edit
    /// directly after a Review still answers that Review.
    /// </remarks>
    private static (int Position, RunStep Step)? AnsweredBy(Run run, int position)
    {
        var answers = run.Steps[position].Kind == RunStepKind.Edit;

        return LastBefore(
            run,
            position,
            earlier => earlier.Performer == RunPerformer.Agent
                && !(answers && earlier is { Kind: RunStepKind.Edit, Origin: not RunStepOrigin.Workflow }));
    }

    /// <summary>
    /// The nearest earlier step a person performed whose answer is still their latest word, and that
    /// answer, or null and nothing when there is no such step.
    /// </summary>
    /// <remarks>
    /// A decision the person answered Continue without resolution with no words is skipped: it
    /// accepts the run as it is rather than saying anything, so the step keeps the gate before it as
    /// the person's latest word. Every other answer — an ordinary gate's, even a wordless one, and a
    /// Continue with feedback's — stops the walk, because the person did say something there.
    /// </remarks>
    private async Task<((int Position, RunStep Step)? Gate, string Words)> LatestPersonWordAsync(
        Run run,
        int position,
        string directory,
        CancellationToken cancellationToken)
    {
        for (var at = position - 1; at >= 0; at--)
        {
            var earlier = run.Steps[at];

            // A locked-files decision is about which files the run keeps, not about the work.
            if (earlier.Performer != RunPerformer.Person || earlier.Origin == RunStepOrigin.LockedFiles)
            {
                continue;
            }

            var words = await AnswerAsync(run, (at, earlier), directory, cancellationToken);

            if (earlier is { Kind: RunStepKind.Approve, Decision: DecideAnswer.ContinueWithoutResolution }
                && words.Length == 0)
            {
                continue;
            }

            return ((at, earlier), words);
        }

        return (null, "");
    }

    /// <summary>
    /// What a person said at a gate, read whole out of the commit that sealed its file, or nothing
    /// when there was no gate before this step or its answer was never sealed.
    /// </summary>
    /// <remarks>
    /// <b>Never throws</b>, except when the step is being cancelled. Reading never blocks a step
    /// (#153): an answer that could not be read is logged, and the step runs without it rather
    /// than failing over words it was only being handed. An empty answer is not a failed read —
    /// a person may send one — so it is handed on as nothing, without a warning.
    /// </remarks>
    private async Task<string> AnswerAsync(
        Run run,
        (int Position, RunStep Step)? gate,
        string directory,
        CancellationToken cancellationToken)
    {
        if (gate is not { } answered || answered.Step.Commit is not { Length: > 0 })
        {
            return "";
        }

        try
        {
            return await WordsOfAsync(run, answered.Step, directory, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Run {RunId} could not read the answer given at {Step}; the step runs without it",
                run.Id,
                answered.Step.Name);

            return "";
        }
    }

    /// <summary>An earlier step's words, read out of the commit that sealed its file.</summary>
    private async Task<string> WordsOfAsync(
        Run run,
        RunStep step,
        string directory,
        CancellationToken cancellationToken) =>
        await commits.FileAsync(
            directory, step.Commit!, StepFiles.PathOf(run, step.Id, step), cancellationToken);

    /// <summary>
    /// Writes the step's words to its file, so the commit about to be written can seal them.
    /// </summary>
    /// <remarks>
    /// <b>Never throws</b>, the same rule <see cref="IStepCommits.PushAsync"/> follows: what a lost
    /// file costs depends on the step, so the caller decides. It says whether the file was written,
    /// because a lost handover fails a Review or Check (#196) and goes in any other step's own
    /// sentence: a log line is not where anyone looks mid-run.
    /// </remarks>
    /// <returns>Whether the file is on disk.</returns>
    private async Task<bool> WriteWordsAsync(
        Run run,
        string relative,
        string message,
        string directory,
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar));

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            await File.WriteAllTextAsync(
                path, message.Length > 0 ? message : "The agent said nothing.", cancellationToken);

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or SecurityException)
        {
            logger.LogWarning(
                ex, "Run {RunId} could not write the step's words to {Path}", run.Id, relative);

            return false;
        }
    }

    /// <summary>Everything worth keeping from one agent run.</summary>
    private sealed record Watched
    {
        public AgentOutcome Outcome { get; init; } = AgentOutcome.Failed;

        public string Message { get; init; } = "";

        public TimeSpan Duration { get; init; }

        public int Turns { get; init; }

        public decimal? SizeInDollars { get; init; }

        public AgentUsage? Usage { get; init; }

        /// <summary>How many tool calls were denied. Expected, and only interesting in bulk.</summary>
        public int Refusals { get; init; }

        public double? AllowanceUsed { get; init; }

        /// <summary>
        /// The agent's own id for this conversation, read off whichever of its first and last
        /// events carried one.
        /// </summary>
        public string? SessionId { get; init; }

        /// <summary>The model the agent said it was running, read off its first event.</summary>
        public string? Model { get; init; }
    }

    private async Task<Watched> WatchAsync(
        IAgentHarness agent,
        string runId,
        int position,
        string step,
        string directory,
        string prompt,
        string? model,
        CancellationToken cancellationToken)
    {
        var outcome = AgentOutcome.Failed;
        var message = "";
        var duration = TimeSpan.Zero;
        var turns = 0;
        decimal? size = null;
        AgentUsage? usage = null;
        var refusals = 0;
        double? allowance = null;
        string? sessionId = null;
        string? ranModel = null;

        try
        {
            await foreach (var next in agent.RunAsync(
                new AgentRunRequest { WorkingDirectory = directory, Prompt = prompt, Model = model },
                cancellationToken))
            {
                // Every event, not only the three kinds below that this step's own verdict needs.
                // Until this existed that was the whole gap: a run's narration was translated into
                // this project's own words and then read by nobody but this switch.
                events.Publish(runId, position, step, next);

                switch (next)
                {
                    case AgentRunStarted started:
                        sessionId ??= started.SessionId;
                        ranModel ??= started.Model is { Length: > 0 } said ? said : null;
                        break;

                    case AgentRefused:
                        refusals++;
                        break;

                    case AgentAllowance used:
                        allowance = used.FiveHourUsed ?? allowance;
                        break;

                    case AgentRunFinished finished:
                        outcome = finished.Outcome;
                        message = finished.Text;
                        duration = finished.Duration;
                        turns = finished.Turns;
                        size = finished.SizeInDollars;
                        usage = finished.Usage;
                        sessionId ??= finished.SessionId;
                        break;
                }
            }
        }
        catch (ProcessRunException ex)
        {
            // The agent could not be started at all. There was no run, so there is nothing to
            // report except why.
            logger.LogError(ex, "The agent could not be started.");

            // Published as well as logged, so opening this step shows why nothing happened rather
            // than an empty transcript. AgentTrouble already exists for exactly this situation.
            events.Publish(runId, position, step, new AgentTrouble(ex.Message));

            return new Watched
            {
                Outcome = AgentOutcome.CouldNotRun,
                Message = ex.Message,
            };
        }

        return new Watched
        {
            Outcome = outcome,
            Message = message.Trim(),
            Duration = duration,
            Turns = turns,
            SizeInDollars = size,
            Usage = usage,
            Refusals = refusals,
            AllowanceUsed = allowance,
            SessionId = sessionId,
            Model = ranModel,
        };
    }

    /// <summary>Never throws but for cancellation: a bookkeeping row must not change what a step did.</summary>
    private void RecordCost(Run run, int position, RunStep step, StepRanWith ranWith, Watched watched)
    {
        try
        {
            costs!.Record(new StepCost
            {
                RunId = run.Id,
                PositionWhenWritten = position,
                StepId = step.Id,
                Attempt = step.Attempt,
                Kind = step.Kind,
                Name = step.Name,
                Origin = step.Origin,
                Round = step.Round,
                Agent = step.Agent ?? run.Agent,
                Program = ranWith.Program,
                Model = ranWith.Model,
                Effort = ranWith.Effort,
                Outcome = watched.Outcome,
                FinishedAt = DateTimeOffset.UtcNow,
                Duration = watched.Duration,
                Turns = watched.Turns,
                SizeInDollars = watched.SizeInDollars,
                Usage = watched.Usage,
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex, "Run {RunId} could not record the cost of its step at position {Position}", run.Id, position);
        }
    }

    /// <summary>What a step's own rules make of the run.</summary>
    private sealed record Verdict(bool Succeeded, bool StageEverything, string? Because);

    /// <summary>
    /// Whether the step did its job, which is not the same question as whether the agent finished.
    /// </summary>
    /// <remarks>
    /// Each step has a different test. A plan is a plan if the agent wrote one. A change is a
    /// change only if the working copy actually differs — unless it is a fix answering a review or
    /// a check, which may correctly find nothing to fix. A check is a pass only if the agent said
    /// so in the one word it was asked for. A review is a review if the reviewer gave one of its
    /// three verdicts — and whichever it gave, the review succeeded.
    /// </remarks>
    private static Verdict Judge(RunStepKind kind, Watched watched, bool touchedFiles, bool mayChangeNothing)
    {
        if (watched.Outcome != AgentOutcome.Succeeded)
        {
            // A failed run still commits, so the failure can be examined rather than guessed at.
            // A plan, a review or a check stages nothing even then: all were told not to edit, and
            // sweeping up files they were not supposed to create would hide the fact that they did.
            return new Verdict(false, kind is not (RunStepKind.Plan or RunStepKind.Review or RunStepKind.Check), null);
        }

        return kind switch
        {
            RunStepKind.Plan => new Verdict(
                watched.Message.Length > 0,
                false,
                watched.Message.Length > 0 ? null : "the agent produced no plan"),

            RunStepKind.Edit when touchedFiles => new Verdict(true, true, null),

            // A fix may correctly find nothing to fix, but only an agent that said something can
            // claim it: one that exits succeeded with no closing words at all did not answer the
            // review or the check, and reading that as "nothing to fix" is how a finding reaches a
            // pull request unaddressed. Plan guards its own empty result the same way.
            RunStepKind.Edit when mayChangeNothing && watched.Message.Length > 0 => new Verdict(true, true, null),

            RunStepKind.Edit when mayChangeNothing => new Verdict(false, true, "the agent said nothing"),

            RunStepKind.Edit => new Verdict(false, true, "the agent finished but changed no files"),

            RunStepKind.Check => CheckVerdictOf(watched.Message) switch
            {
                CheckVerdict.Pass => new Verdict(true, false, null),
                CheckVerdict.Fail => new Verdict(false, false, FailBecause(watched.Message)),
                CheckVerdict.Blocked => new Verdict(false, false, BlockedBecause(watched.Message)),
                _ => new Verdict(false, false, "the agent did not say whether the check passed"),
            },

            RunStepKind.Review when ReviewReply.VerdictOf(watched.Message) is not null =>
                new Verdict(true, false, null),

            RunStepKind.Review when string.IsNullOrWhiteSpace(watched.Message) =>
                new Verdict(false, false, "the reviewer said nothing"),

            RunStepKind.Review => new Verdict(
                false,
                false,
                "the reviewer answered, but the tool could not read a verdict from its answer"),

            _ => new Verdict(false, false, "this step is not the agent's to run"),
        };
    }

    /// <summary>
    /// Whether the check reported a pass, a failure, a block, or none of the three.
    /// </summary>
    /// <remarks>
    /// Null is a real answer and is treated as a failure on purpose. An agent that ignored the one
    /// instruction it was given about its reply has not demonstrated a passing build, and quietly
    /// reading that as success is how a broken change reaches a pull request.
    /// </remarks>
    private static CheckVerdict? CheckVerdictOf(string message)
    {
        foreach (var line in message.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            if (line.StartsWith("PASS", StringComparison.OrdinalIgnoreCase)) return CheckVerdict.Pass;
            if (line.StartsWith("FAIL", StringComparison.OrdinalIgnoreCase)) return CheckVerdict.Fail;
            if (line.StartsWith("BLOCKED", StringComparison.OrdinalIgnoreCase)) return CheckVerdict.Blocked;
        }

        return null;
    }

    /// <summary>
    /// The reason a check's BLOCKED line gives, read after the word, or <c>it gave no reason</c>
    /// when the line names none.
    /// </summary>
    /// <remarks>Cut at 200 characters, as <see cref="FailBecause"/> cuts a FAIL's reason.</remarks>
    private static string BlockedBecause(string message)
    {
        var line = message
            .Split('\n')
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith("BLOCKED", StringComparison.OrdinalIgnoreCase));

        var why = line is null ? "" : line["BLOCKED".Length..].TrimStart(':', ' ').Trim();

        return why.Length == 0 ? "it gave no reason" : why.Shortened();
    }

    /// <summary>
    /// What a check's FAIL names as the failure: the words after <c>FAIL</c> on the verdict line,
    /// or the line after it, or the reply's first line when the FAIL line is all it wrote.
    /// </summary>
    /// <remarks>
    /// The prompt puts the failing thing on the line after the verdict, but a reply may name it on
    /// the verdict line itself instead. When it does not, the next line may be item 3 or 4 rather
    /// than the missing item 2, so a line that is those items is not read as the reason. Nor is a
    /// line with no words in it, such as a code fence or a rule, which would leave the board
    /// reading a lone period.
    /// </remarks>
    private static string FailBecause(string message)
    {
        var lines = message
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

        var verdict = lines.FindIndex(l => l.StartsWith("FAIL", StringComparison.OrdinalIgnoreCase));
        if (verdict < 0) return FirstLine(message);

        if (NamesTheFailure(lines[verdict], out var onVerdictLine))
        {
            return onVerdictLine.Shortened();
        }

        if (verdict + 1 < lines.Count && !NamesALaterItem(lines[verdict + 1]))
        {
            var why = Unmarked(lines[verdict + 1]);
            if (why.Any(char.IsLetterOrDigit))
            {
                return why.Shortened();
            }
        }

        return FirstLine(message);
    }

    /// <summary>
    /// Whether a FAIL line names the failure itself, and the words it names.
    /// </summary>
    /// <remarks>
    /// A line is a FAIL when it starts with <c>FAIL</c>, so it may be <c>FAILED</c> or <c>FAIL.</c>
    /// whose tail is the rest of the verdict word rather than a failure. Only the end of the word
    /// or a separator after it, followed by real words, makes the rest the failure.
    /// </remarks>
    private static bool NamesTheFailure(string line, out string why)
    {
        var rest = line["FAIL".Length..];
        why = "";

        if (rest.Length > 0 && rest[0] is not (':' or ' ' or '-' or '—' or '–'))
        {
            return false;
        }

        why = rest.TrimStart(':', ' ', '-', '—', '–').Trim();
        return why.Any(char.IsLetterOrDigit);
    }

    /// <summary>
    /// Whether a reply line is one of the Check reply's later items — a numbered command line, the
    /// <c>Left out:</c> line or the <c>Verify:</c> line — rather than a missing item 2.
    /// </summary>
    /// <remarks>
    /// The numbered line and the Verify line are read the way <see cref="VerifyOf"/> reads them, so
    /// a dressed <c>**Verify**:</c> or a <c>(3)</c> counts here too, and a reason that opens with a
    /// version such as "10.0.100" is not taken for item 10.
    /// </remarks>
    private static bool NamesALaterItem(string raw)
    {
        var line = raw.Trim();

        if (NumberedItem.IsMatch(line)
            && int.TryParse(string.Concat(line.TrimStart('(').TakeWhile(char.IsAsciiDigit)), out var item)
            && item >= 3)
        {
            return true;
        }

        return VerifyLine.IsMatch(line)
            || Unmarked(line).StartsWith("Left out:", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The flag a reply raised, read off a line on its own the way
    /// <see cref="ReviewReply.VerdictOf"/> reads a verdict: <c>FLAG: scope: one question</c> becomes
    /// a flag whose category is <c>scope</c> and whose question is the words after it. An unknown
    /// category is read as <c>ambiguous</c>, and the question is kept.
    /// </summary>
    /// <remarks>
    /// The flag sits in a numbered list of what to reply with, so a reply may number it, bullet it
    /// or wrap it in bold or backticks; those marks are not part of the line, and a flag written
    /// with them must still stop the loop at a decision. The same list tempts a reply to fill in
    /// every item, so <c>FLAG: none</c> is a step saying it is not stuck, and stopping on it would
    /// halt a healthy loop to ask the person a question nobody asked.
    /// </remarks>
    private static Flag? FlagOf(string message)
    {
        foreach (var line in message.Split('\n').Select(Unmarked))
        {
            if (!line.StartsWith("FLAG:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var rest = line["FLAG:".Length..].Trim().Trim('*', '`').Trim();

            if (SaysNothing(rest))
            {
                continue;
            }

            var colon = rest.IndexOf(':');

            if (colon < 0)
            {
                return new Flag { Category = "ambiguous", Question = rest };
            }

            var category = FlagCategories.Read(rest[..colon].Trim());
            var question = rest[(colon + 1)..].Trim();

            return new Flag { Category = category, Question = question };
        }

        return null;
    }

    /// <summary>
    /// A reply line without the list number, bullet, bold or backticks a reply may put around it.
    /// </summary>
    private static string Unmarked(string raw)
    {
        var line = raw.Trim();
        var digits = line.TakeWhile(char.IsAsciiDigit).Count();

        if (digits > 0 && line.Length > digits && line[digits] is '.' or ')')
        {
            line = line[(digits + 1)..];
        }
        else if (line.Length > 1 && line[0] is '-' or '+' or '>' && line[1] == ' ')
        {
            line = line[1..];
        }

        return line.Trim().Trim('*', '`').Trim();
    }

    /// <summary>Whether the words after <c>FLAG:</c> say there is nothing to flag.</summary>
    private static bool SaysNothing(string rest) =>
        rest.TrimEnd('.').Trim().ToLowerInvariant() is "" or "none" or "n/a" or "no" or "nothing" or "no flag";

    /// <summary>
    /// Whether a review marked one of its Must fix findings with <c>(again)</c>, saying it repeats
    /// a finding that was under Must fix earlier in the review thread it was handed (#212, #309).
    /// Read off the marker's own text, so the exact form is what counts rather than a guess at
    /// what the reviewer meant.
    /// </summary>
    private static bool NoProgressIn(string message)
    {
        // The mark only means anything on a Must fix finding, and a repeat review is told to put it
        // at the end of one. Reading the whole reply would also match "(again)" in an Optional
        // finding, an assumption or a scope note, and a passing review would then stop the loop at
        // a decision as though it had made no progress.
        return StepReply.MustFixFindingsOf(message)
            .Any(finding => finding.Contains("(again)", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A Resolve whose base merge is clean now: no agent runs, and the merge is committed as it
    /// stands, so the branch carries what the base added.
    /// </summary>
    private async Task<AgentStepResult> CommitCleanMergeAsync(
        Run run,
        int position,
        RunStep step,
        string stepBase,
        string directory,
        CancellationToken stoppingToken)
    {
        var detail = $"The base branch {run.BaseBranch} merged without a conflict this time.";

        var wordsFile = StepFiles.PathOf(run, step.Id, step);
        var wroteWords = await WriteWordsAsync(run, wordsFile, detail, directory, stoppingToken);

        string? commit = null;

        try
        {
            commit = await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = $"Merge {run.BaseBranch} {Card(run)}",
                    StageEverything = true,
                    AlsoStage = [record.PathOf(run), wordsFile],
                    Trailers = StepTrailers.For(
                        run,
                        step.Name.ToLowerInvariant(),
                        step.Id,
                        position,
                        stepBase,
                        StepOutcome.Succeeded,
                        attempt: step.Attempt,
                        cause: StepTrailers.CauseOf(step.Attempt)),
                },
                stoppingToken);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not commit its {Step} step", run.Id, step.Name);
        }

        if (commit is not null && run.Branch is { Length: > 0 } branch)
        {
            await commits.PushAsync(directory, branch, stoppingToken);
        }

        if (!wroteWords)
        {
            detail += " Its words could not be written to its file.";
        }

        return new AgentStepResult
        {
            Succeeded = true,
            Detail = detail,
            Commit = commit,
            Outcome = AgentOutcome.Succeeded,
        };
    }

    /// <summary>A list of file names, at most five, then how many were left unnamed.</summary>
    internal static string FilesNamed(IReadOnlyList<string> files)
    {
        var named = string.Join(", ", files.Take(5));

        return files.Count > 5 ? $"{named}, and {files.Count - 5} more" : named;
    }

    /// <summary>
    /// The locked files about to be committed, or none when the repository locks nothing.
    /// </summary>
    /// <remarks>
    /// A guard that cannot read the working copy holds nothing and says so in the log: the commit
    /// that follows asks git the same questions, and it fails the step if git is gone.
    /// </remarks>
    private async Task<IReadOnlyList<string>> HeldAsync(
        Run run,
        TaskBrief brief,
        string directory,
        CancellationToken cancellationToken)
    {
        if (lockedFiles is null)
        {
            return [];
        }

        try
        {
            return await lockedFiles.HeldAsync(directory, $"{brief.Title}\n{brief.Body}", cancellationToken);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not check its change against the locked files", run.Id);

            return [];
        }
    }

    private async Task<string?> RecordAsync(
        string description,
        Run run,
        int position,
        RunStep step,
        string stepBase,
        Watched watched,
        Verdict verdict,
        CheckVerdict? checkVerdict,
        string wordsFile,
        string directory,
        IReadOnlyList<string> held,
        CancellationToken cancellationToken)
    {
        var name = step.Name.ToLowerInvariant();

        // A run that spent the account's allowance is interrupted, not failed (#197): its commit
        // says so in its subject and its outcome trailer, exactly as a cancel says cancelled.
        var ranOutOfAllowance = watched.Outcome == AgentOutcome.OutOfAllowance;

        try
        {
            return await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = ranOutOfAllowance
                        ? $"Interrupted {name} {Card(run)}"
                        : Subject(run, step.Kind, verdict.Succeeded, checkVerdict),
                    StageEverything = verdict.StageEverything,

                    // The step's words file as well as the record: the commit is the seal on both,
                    // and the file has to ride in it or it is not read back from anywhere.
                    AlsoStage = [record.PathOf(run), wordsFile],
                    Trailers = StepTrailers.For(
                        run,
                        name,
                        step.Id,
                        position,
                        stepBase,
                        ranOutOfAllowance ? StepOutcome.Interrupted
                            : verdict.Succeeded ? StepOutcome.Succeeded : StepOutcome.Failed,
                        description,
                        watched.SessionId,
                        step.Attempt,
                        StepTrailers.CauseOf(step.Attempt),
                        held),
                },
                cancellationToken);
        }
        catch (GitCommandException ex)
        {
            // The step happened; only the record of it failed. Saying so is better than losing
            // both, and the working copy still holds whatever the agent did.
            logger.LogWarning(ex, "Run {RunId} could not commit its {Step} step", run.Id, name);

            return null;
        }
    }

    /// <summary>
    /// Commits whatever a Review or a Check left in the working copy besides its record and words,
    /// in a commit of its own right after the step's, and hands back that commit as the step's.
    /// </summary>
    /// <remarks>
    /// The stray files are the step's doing whether or not it claimed them, so they are named in a
    /// commit of their own rather than left for the next step to absorb. That commit carries the
    /// step's trailers and any locked files among them, so Drop at the decision after the step reads
    /// them back and puts them where they were before it. A commit that cannot be written is logged
    /// and the step's own commit is kept, exactly as a lost step commit is today.
    /// </remarks>
    private async Task<(string Commit, IReadOnlyList<string> Held, IReadOnlyList<string> Files)> CommitApartAsync(
        Run run,
        int position,
        RunStep step,
        string stepBase,
        string directory,
        TaskBrief brief,
        Watched watched,
        Verdict verdict,
        string description,
        string commit,
        IReadOnlyList<string> held,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> stray;

        try
        {
            stray = await commits.ChangedPathsAsync(directory, cancellationToken);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not list what its {Step} step left behind", run.Id, step.Name);

            return (commit, held, Array.Empty<string>());
        }

        if (stray.Count == 0)
        {
            return (commit, held, Array.Empty<string>());
        }

        var name = step.Name.ToLowerInvariant();
        var left = await HeldAsync(run, brief, directory, cancellationToken);

        try
        {
            var apart = await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = $"Files left by the {name} {Card(run)}",
                    StageEverything = false,
                    AlsoStage = stray,
                    Trailers = StepTrailers.For(
                        run,
                        name,
                        step.Id,
                        position,
                        stepBase,
                        watched.Outcome == AgentOutcome.OutOfAllowance ? StepOutcome.Interrupted
                            : verdict.Succeeded ? StepOutcome.Succeeded : StepOutcome.Failed,
                        description,
                        watched.SessionId,
                        step.Attempt,
                        StepTrailers.CauseOf(step.Attempt),
                        left),
                },
                cancellationToken);

            return (apart, left, stray);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not commit what its {Step} step left behind", run.Id, name);

            return (commit, held, Array.Empty<string>());
        }
    }

    public async Task<string?> RecordCancelAsync(
        Run run,
        int position,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(position, run.Steps.Count);

        if (run.Directory is not { } directory)
        {
            return null;
        }

        var step = run.Steps[position];
        var name = step.Name.ToLowerInvariant();
        string commit;

        try
        {
            // A cancel can land while a Resolve's merge is open. Closing it first keeps the cancel
            // commit from concluding that merge, whatever the agent had done to the files.
            if (baseMerge is not null)
            {
                await baseMerge.CloseAnyAsync(directory, cancellationToken);
            }

            var stepBase = await commits.HeadAsync(directory, cancellationToken);
            var description = await agents.Get(step.Agent ?? run.Agent).DescribeAsync(cancellationToken);

            // The record shows the run as the row is about to: this step cancelled and everything
            // after it waiting, drawn as skipped, so the branch and the board agree once the row
            // catches up.
            await record.WriteAsync(
                run.Cancelled(position, RunEdits.CancelledByAPerson),
                directory,
                cancellationToken);

            // Everything staged, whatever the kind: the agent was ended part-way, so what it left
            // is the attempt's only evidence. No words file and no session trailer, because an
            // agent that was killed never finished its reply.
            commit = await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = $"Cancelled {name} {Card(run)}",
                    Body = RunEdits.CancelledByAPerson,
                    StageEverything = true,
                    AlsoStage = [record.PathOf(run)],
                    Trailers = StepTrailers.For(
                        run,
                        name,
                        step.Id,
                        position,
                        stepBase,
                        StepOutcome.Cancelled,
                        description,
                        attempt: step.Attempt,
                        cause: StepTrailers.CauseOf(step.Attempt)),
                },
                cancellationToken);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not commit the cancel of its {Step} step", run.Id, name);

            return null;
        }

        // A push that fails is logged inside the push itself and changes nothing about the cancel.
        if (run.Branch is { Length: > 0 } branch)
        {
            await commits.PushAsync(directory, branch, cancellationToken);
        }

        return commit;
    }

    private static string Subject(Run run, RunStepKind kind, bool succeeded, CheckVerdict? checkVerdict)
    {
        var verb = kind switch
        {
            RunStepKind.Plan => succeeded ? "Plan" : "Failed to plan",
            RunStepKind.Edit => succeeded ? "Change" : "Failed to change",
            RunStepKind.Review => succeeded ? "Review" : "Failed review",
            _ => succeeded ? "Check" : checkVerdict == CheckVerdict.Blocked ? "Blocked check" : "Failed check",
        };

        return $"{verb} {Card(run)}";
    }

    /// <summary>
    /// The card as a subject names it: <c>#31 — The agent steps</c>, or <c>card</c>.
    /// </summary>
    /// <remarks>
    /// Shared with the coordinator so a retry's "left behind" and "Retry" commits name the card
    /// the way a step's own subject does, rather than a second wording that could drift from it.
    /// </remarks>
    internal static string Card(Run run)
    {
        var card = run.CardNumber is { } number ? $"#{number}" : "card";
        var title = run.CardTitle.Length > 0 ? $" — {run.CardTitle}" : "";

        return $"{card}{title}";
    }

    /// <summary>The sentence the board shows. No jargon, no stack traces, no raw output.</summary>
    private static string Explain(
        RunStep step,
        Watched watched,
        Verdict verdict,
        CheckVerdict? checkVerdict,
        DiffSize size,
        string? commit,
        bool changedNothing,
        bool answersReview)
    {
        var recorded = commit is null ? "" : $" Recorded as {commit[..7]}.";

        if (watched.Outcome == AgentOutcome.OutOfAllowance)
        {
            return "Interrupted because the account's allowance ran out. Nothing is wrong with the"
                + $" work; retry the run once the allowance resets.{recorded}";
        }

        if (watched.Outcome == AgentOutcome.CouldNotRun)
        {
            return $"The agent could not be started: {watched.Message}";
        }

        if (watched.Outcome == AgentOutcome.TimedOut)
        {
            return $"The agent was stopped after {watched.Duration.TotalMinutes:0} minutes without finishing.";
        }

        if (checkVerdict == CheckVerdict.Blocked)
        {
            var why = verdict.Because ?? "it gave no reason";

            return "The check was blocked by something outside the change:"
                + $" {AsSentence(why)}{recorded}";
        }

        if (!verdict.Succeeded)
        {
            var because = verdict.Because ?? FirstLine(watched.Message);

            return $"The {step.Name.ToLowerInvariant()} step failed: {AsSentence(because)}{recorded}";
        }

        return step.Kind switch
        {
            RunStepKind.Plan =>
                $"Read the card and wrote a plan in {watched.Duration.TotalSeconds:0}s.{recorded}",

            // A fix that changed no files of its own leaves a commit carrying only the run's own
            // bookkeeping, so reporting a size would describe the tool's files rather than the
            // work. The card's sentence is only printed when the fixer's own reply claimed it,
            // because a fix may change nothing and still decline a finding. Only a fix answering a
            // review is asked for those words; after a failed Check its reason is the news (#477).
            RunStepKind.Edit when changedNothing && answersReview && SaysNothingToFix(watched.Message) =>
                $"Nothing to fix.{recorded}",

            RunStepKind.Edit when changedNothing =>
                $"Changed nothing in {watched.Duration.TotalSeconds:0}s. It said:"
                + $" {AsSentence(FirstLine(watched.Message))}{recorded}",

            RunStepKind.Edit =>
                $"Changed {size.Describe()} in {watched.Duration.TotalSeconds:0}s.{recorded}",

            RunStepKind.Review =>
                $"Reviewed the change in {watched.Duration.TotalSeconds:0}s: {ReviewReply.VerdictOf(watched.Message)?.ToString().ToUpperInvariant()}.{recorded}",

            // A passing Check carries its own Verify line, so the pull request never reads "passed"
            // over a plan's check that was not run.
            _ => size.IsNothing
                ? $"The build and tests passed.{VerifyOf(watched.Message)}{recorded}"
                : $"The build and tests passed, after also changing {size.Describe()}."
                    + $"{VerifyOf(watched.Message)}{recorded}",
        };
    }

    /// <summary>
    /// The Check reply's "Verify:" line as a sentence with a leading space, or " Verify: not
    /// reported." when the reply has no readable one.
    /// </summary>
    /// <remarks>
    /// The reply is asked for as a numbered list, and agents dress the line up, so it is read past a
    /// list number, bullet, heading mark, and bold or code marks around the word: "4. Verify:",
    /// "- **Verify:**", "**Verify**:" and "### Verify:" all count. When the line comes more than
    /// once the last one wins, because the reply puts Verify last. A Verify line with nothing after
    /// it takes the next line, unless that line is the next numbered item.
    /// <para>
    /// A pass with no readable Verify line says so rather than reading as a plain pass, so the
    /// pull request never reads "passed" over a plan's check it cannot vouch for.
    /// </para>
    /// </remarks>
    private static string VerifyOf(string message)
    {
        var lines = message.Split('\n').Select(l => l.Trim()).ToArray();
        string? said = null;

        for (var i = 0; i < lines.Length; i++)
        {
            var verify = VerifyLine.Match(lines[i]);

            if (!verify.Success)
            {
                continue;
            }

            var value = WithoutMarks(verify.Groups["said"].Value);

            if (value.Length == 0 && i + 1 < lines.Length && !NumberedItem.IsMatch(lines[i + 1]))
            {
                value = WithoutMarks(lines[i + 1].TrimStart('-', '*', '•', ' '));
            }

            if (value.Length > 0)
            {
                said = value;
            }
        }

        if (said is null)
        {
            return " Verify: not reported.";
        }

        var line = "Verify: " + said;
        return " " + AsSentence(line.Shortened());
    }

    /// <summary>
    /// A line that is only list, heading, bold or code marks, then the word Verify, then a colon.
    /// </summary>
    /// <remarks>
    /// Nothing but marks may come before the word, so a sentence that mentions "Verify:" midway,
    /// or a line such as "4.5 seconds", is not taken for it.
    /// </remarks>
    private static readonly Regex VerifyLine = new(
        @"^[\s\d.()\-*•#>`_]*verify[\s*_`]*:(?<said>.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A line that starts the next numbered item, such as "5." or "(5)".</summary>
    private static readonly Regex NumberedItem = new(@"^\(?\d+[.)]\s");

    /// <summary>The text with the bold and code marks left around it taken off.</summary>
    private static string WithoutMarks(string text) =>
        text.Trim().Trim('*', '`').TrimStart('_').Trim();

    private static string FirstLine(string message)
    {
        var line = message
            .Split('\n')
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.Length > 0) ?? "the agent gave no reason";

        return line.Shortened();
    }

    /// <summary>
    /// The line as a sentence, with a period only when it does not already end in a period or an
    /// ellipsis.
    /// </summary>
    /// <remarks>
    /// The agent's own line usually ends in a period, and a cut <see cref="FirstLine"/> ends in an
    /// ellipsis, so adding one unconditionally would print ".." or "….".
    /// </remarks>
    private static string AsSentence(string line) =>
        line.EndsWith('.') || line.EndsWith('…') ? line : line + ".";

    /// <summary>
    /// Whether the fixer's own reply said there was nothing to fix.
    /// </summary>
    /// <remarks>
    /// The prompt asks for exactly those words when there are no Must fix findings, and for one
    /// line per finding otherwise, so the claim is read from the reply's first line. Searching the
    /// whole reply would also match a decline reason that happens to mention fixing nothing, and
    /// the board would then print "Nothing to fix." over a finding the fixer declined.
    /// </remarks>
    private static bool SaysNothingToFix(string message) =>
        FirstLine(message).StartsWith("Nothing to fix", StringComparison.OrdinalIgnoreCase);
}
