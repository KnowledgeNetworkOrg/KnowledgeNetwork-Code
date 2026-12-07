using System.Collections.Concurrent;
using System.Diagnostics;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Power;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.LiveUpdates;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Builders;

/// <summary>
/// How a run walks its five steps.
/// </summary>
/// <remarks>
/// The sequencing is the whole subject here, so everything a step actually does is replaced by
/// something that reports an answer immediately. What must hold is that the steps happen in order,
/// and that a failure stops the run <em>visibly</em>: a step nobody will now reach has to look
/// different from one still coming. What one step hands the next is no longer this class's business
/// — the words travel in files, read by the step runner itself.
/// <para>
/// The helpers every test shares, not a test class itself: each subject is its own class derived
/// from this one (<c>RunCoordinatorCancelAsyncTests</c> and the rest), because xUnit runs one
/// class's tests one after another and separate classes side by side.
/// </para>
/// </remarks>
public abstract partial class RunCoordinatorTestsBase
{
    // Short names for the three origins, so a run's list of steps reads a round to a line.
    private protected const RunStepOrigin W = RunStepOrigin.Workflow;

    private protected const RunStepOrigin RL = RunStepOrigin.ReviewLoop;

    /// <summary>
    /// How long the coordinator's silence watch waits between its looks: a copy of the
    /// coordinator's own, which the tests cannot read.
    /// </summary>
    private protected static readonly TimeSpan SilencePoll = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How many looks a wait may take when it moves a pretend clock on without reaching the state:
    /// a missing note that the clock alone would never show has to fail in seconds, not in the
    /// give-up time.
    /// </summary>
    private protected const int MostPollsWaited = 20;

    /// <summary>
    /// A clock move far past one look of the silence watch, for a test that moves the clock once
    /// and then checks nothing happened. Moved by exactly <see cref="SilencePoll"/>, such a test
    /// would see no look at all once the coordinator's poll grew, and would pass without proving
    /// anything. A poll longer than this move would do the same, so raise it with the poll.
    /// </summary>
    private protected static readonly TimeSpan WellPastALook = TimeSpan.FromMinutes(10);

    /// <summary>
    /// A list with a Check and no Review, which a start reads as the review block: the Check, then
    /// the Review that goes with it.
    /// </summary>
    private protected static ListSource NoReviewList() => new(WorkflowStepsBuilder.OfKinds(
        RunStepKind.Prepare,
        RunStepKind.Plan,
        RunStepKind.Edit,
        RunStepKind.Check,
        RunStepKind.Land));

    /// <summary>A list with no Check, no Review and no approve, for a run that lands without any review.</summary>
    private protected static ListSource NoBlockList() => new(WorkflowStepsBuilder.OfKinds(
        RunStepKind.Prepare,
        RunStepKind.Plan,
        RunStepKind.Edit,
        RunStepKind.Land));

    /// <summary>The list the approval tests run: a plan, the gate, then the rest.</summary>
    private protected static ListSource ApproveList() => new(WorkflowStepsBuilder.OfKinds(
        RunStepKind.Prepare,
        RunStepKind.Plan,
        RunStepKind.Approve,
        RunStepKind.Edit,
        RunStepKind.Check,
        RunStepKind.Land));

    /// <summary>A list with two Reviews on the workflow's list, both able to start the loop.</summary>
    private protected static ListSource TwoWorkflowReviews(int maxFixes = Workflow.DefaultMaxFixes) => new(
    [
        new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
        new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
        new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
        new()
        {
            Kind = RunStepKind.Review,
            Name = "Review",
            Performer = RunPerformer.Agent,
            MaxFixes = maxFixes,
        },
        new()
        {
            Kind = RunStepKind.Review,
            Name = "Review",
            Performer = RunPerformer.Agent,
            MaxFixes = maxFixes,
        },
        new() { Kind = RunStepKind.Check, Name = "Check", Performer = RunPerformer.Agent },
        new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
    ]);

    /// <summary>
    /// Starts a run on <see cref="FlaggingOnce"/>'s steps, waits for its Decide, and answers it with
    /// Pause, so the run rests there. The coordinator must be built with those steps.
    /// </summary>
    private protected static async Task<Run> PausedAtADecide(
        RunCoordinator coordinator, WatchedRunStore store, StartRunRequest? request = null)
    {
        var started = await coordinator.StartAsync(request ?? Request());
        await WaitForDecide(store, started.Id);

        (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded.ShouldBeTrue();

        return store.Find(started.Id)!;
    }

    /// <summary>
    /// Pauses a run at its Decide, cancels it and retries it, as a person would, so it waits at that
    /// decision again. Built with <see cref="FlaggingOnce"/>'s steps, like <see cref="PausedAtADecide"/>.
    /// </summary>
    private protected static async Task<(string Id, int DecideAt)> PausedCancelledAndRetried(
        RunCoordinator coordinator, WatchedRunStore store)
    {
        var paused = await PausedAtADecide(coordinator, store);
        var decideAt = paused.Steps.ToList().FindIndex(step => step.Name == "Decide");

        // The pass that reached the decision has to come to rest before a cancel and a retry follow it.
        await WaitUntilNoPassUnderWay(coordinator);

        (await coordinator.CancelAsync(paused.Id))!.Succeeded.ShouldBeTrue();

        var retried = await coordinator.RetryAsync(paused.Id);

        retried!.Succeeded.ShouldBeTrue(retried.Detail);

        return (paused.Id, decideAt);
    }

    /// <summary>Each step from <paramref name="from"/> on, as its name, origin and round.</summary>
    private protected static List<(string Name, RunStepOrigin Origin, int? Round)> Marks(Run run, int from = 3) =>
        [.. run.Steps.Skip(from).Select(step => (step.Name, step.Origin, step.Round))];

    /// <summary>A run's moves as the position each was written at, from-state, event and to-state, in order.</summary>
    private protected static List<(int PositionWhenWritten, RunStepState From, StepEvent Event, RunStepState To)> Tuples(
        IEnumerable<StepMove> moves) =>
        [.. moves.Select(move => (move.PositionWhenWritten, move.FromState, move.Event, move.ToState))];

    private protected static async Task<Run> RunToCompletion(
        IAgentStepRunner steps,
        ILandingStep? landing = null,
        IRunStatusReporter? reporter = null,
        IRunEventHub? events = null,
        IStepCommits? commits = null,
        IWorkflowSource? workflows = null,
        IPullRequestClient? pullRequests = null,
        StartRunRequest? request = null,
        IAgentHarnessRegistry? agents = null,
        IAgentModels? agentModels = null,
        IBaseMerge? baseMerge = null,
        IMachinePower? power = null,
        bool discard = true,
        IConflictJudge? judge = null,
        Profiles.IHowARunGoesSource? howARunGoes = null,
        ILoggerFactory? loggerFactory = null)
    {
        return await WithFreshStore(async store =>
        {
            var workspaces = new PretendWorkspaces();

            var builder = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkspaces(workspaces);

            // Only what the test gave; the builder's quiet stand-in fills the rest.
            if (landing is not null)
            {
                builder.WithLanding(landing);
            }

            if (workflows is not null)
            {
                builder.WithWorkflows(workflows);
            }

            if (reporter is not null)
            {
                builder.WithReporter(reporter);
            }

            if (events is not null)
            {
                builder.WithEvents(events);
            }

            if (commits is not null)
            {
                builder.WithCommits(commits);
            }

            if (pullRequests is not null)
            {
                builder.WithPullRequests(pullRequests);
            }

            if (agents is not null)
            {
                builder.WithAgents(agents);
            }

            if (agentModels is not null)
            {
                builder.WithAgentModels(agentModels);
            }

            if (baseMerge is not null)
            {
                builder.WithBaseMerge(baseMerge);
            }

            if (power is not null)
            {
                builder.WithPower(power);
            }

            if (judge is not null)
            {
                builder.WithJudge(judge);
            }

            if (howARunGoes is not null)
            {
                builder.WithHowARunGoes(howARunGoes);
            }

            if (loggerFactory is not null)
            {
                builder.WithLoggerFactory(loggerFactory);
            }

            using var coordinator = builder.Build();

            var started = await coordinator.StartAsync(request ?? Request());

            // The run happens on its own task, because a first clone takes minutes and nothing
            // should wait on that to draw a card. So this waits for it rather than assuming it is
            // done, and waits past the end for the rest of the pass: the description rebuilt after
            // landing follows the move that finishes the run.
            var current = await AtRest(store, started.Id, run => run.State is RunState.Failed or RunState.Finished);

            // Normally also the only place the pretend working copy gets cleaned up, which exercises
            // discarding a run at the same time. A test that reads what the run published before any
            // discard passes false.
            if (discard)
            {
                await Discarded(coordinator, started.Id);

                workspaces.Released.ShouldHaveSingleItem();
            }

            return current;
        });
    }

    /// <summary>
    /// A fresh <see cref="SqliteRunStore"/> on its own temporary file, per the rule that tests
    /// never touch this machine's own <c>%LocalAppData%\KnowledgeNetwork-Code</c>, watched so the
    /// waits below wake on its writes.
    /// </summary>
    private protected static Task WithFreshStore(Func<WatchedRunStore, Task> body) =>
        WithFreshStore(async store =>
        {
            await body(store);

            return true;
        });

    private protected static async Task<T> WithFreshStore<T>(Func<WatchedRunStore, Task<T>> body)
    {
        var folder = new TempFolder("kn-coordinator-");
        var store = new WatchedRunStore(new SqliteRunStore(
            Path.Combine(folder.Path, "runs.db"), NullLogger<SqliteRunStore>.Instance, TimeProvider.System));

        try
        {
            return await body(store);
        }
        finally
        {
            // Leftover clean-up and the pool release are safe only once nothing is still writing
            // to runs.db.
            await WaitForBackgroundWork(store);

            try
            {
                // A run the test never discarded still holds a pretend working copy.
                store.DisposeLeftovers();
            }
            finally
            {
                // The pool otherwise keeps the file open and the delete fails.
                SqliteFiles.LetGoOfDatabasesIn(folder.Path);

                folder.Dispose();
            }
        }
    }

    /// <summary>
    /// Waits for the store's background run work, naming the test it outlived: work still writing
    /// would otherwise fail the delete or leave a write for a test that never sees it.
    /// </summary>
    private static async Task WaitForBackgroundWork(WatchedRunStore store)
    {
        var name = TestName();

        try
        {
            var work = store.AllWorkUnderWay();

            if (work.IsCompleted)
            {
                return;
            }

            Say($"Background run work outlived the test: {name}");

            try
            {
                await work.WaitAsync(TestWaits.StuckAfter);
            }
            catch (TimeoutException)
            {
                Say($"Background run work did not finish within {TestWaits.StuckAfter}: {name}");
            }
        }
        catch (Exception)
        {
            // A wait that throws here would hide the test's own failure.
        }
    }

    private static string TestName()
    {
        try
        {
            return TestContext.Current.Test?.TestDisplayName ?? "(unknown test)";
        }
        catch
        {
            return "(unknown test)";
        }
    }

    private static void Say(string message)
    {
        try
        {
            TestContext.Current.SendDiagnosticMessage(message);
        }
        catch
        {
            // Reporting is a courtesy; it must not be what fails a test.
        }
    }

    /// <summary>A run that walked every step and opened a pull request — what Merge acts on.</summary>
    private protected static Run FinishedRun() => RunBuilder.Usual().Build()
        .Succeeded(0, "Copied the repository and cut a branch.")
        .Succeeded(1, "Wrote a plan.")
        .Succeeded(2, "Made the change.")
        .Succeeded(3, "Reviewed the change: PASS.")
        .Succeeded(4, "The checks passed.")
        .Succeeded(5, "Pushed the branch and opened pull request #50.") with
    {
        PullRequestNumber = 50,
        PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
    };

    /// <summary>
    /// A finished run with everything Discard can act on: a pull request, a branch, a working copy,
    /// and the card and column it started from.
    /// </summary>
    private protected static Run FinishedRunWithCard(string id = "aaaaaaaa") =>
        FinishedRun() with
        {
            Id = id,
            Branch = $"run/31-the-agent-steps-{id}",
            Directory = Path.Combine(Path.GetTempPath(), $"kn-discard-{id}"),
            BaseBranch = "main",
            BaseCommit = PretendCommits.Head,
            ItemId = "PVTI_abc123",
            StartedFromStatus = "In progress",
        };

    /// <summary>
    /// Steps that all go fine, with each Review in turn giving the next verdict scripted, and the
    /// last one again once the script runs out.
    /// </summary>
    private protected static PretendSteps Reviewing(params ReviewVerdict[] verdicts)
    {
        var reviews = 0;

        return new PretendSteps(step => step == "Review"
            ? PretendSteps.Fine(step) with { Verdict = verdicts[Math.Min(reviews++, verdicts.Length - 1)] }
            : PretendSteps.Fine(step));
    }

    /// <summary>
    /// Steps whose first Review raises a flag, then every later Review passes, so a test can watch a
    /// run wait at a decision and then answer it.
    /// </summary>
    private protected static PretendSteps FlaggingOnce(string category = "scope", string question = "Is this too broad?")
    {
        var raised = false;

        return new PretendSteps(step =>
        {
            if (step != "Review")
            {
                return PretendSteps.Fine(step);
            }

            if (!raised)
            {
                raised = true;

                return PretendSteps.Fine(step) with
                {
                    Verdict = ReviewVerdict.Revise,
                    Flag = new Flag { Category = category, Question = question },
                };
            }

            return PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Pass };
        });
    }

    /// <summary>
    /// Steps that all go fine, with each Check in turn giving the next verdict scripted, and the
    /// last one again once the script runs out. A null script is a check that gave no verdict.
    /// </summary>
    /// <remarks>
    /// A FAIL fails the step the way the step runner does, with a line naming what failed in its
    /// sentence, numbered so a test can tell which Check a sentence came from. The real step runner
    /// reads that line from the check's reply; this one makes it up.
    /// </remarks>
    private protected static PretendSteps Checking(params CheckVerdict[]? verdicts)
    {
        var checks = 0;

        return new PretendSteps(step =>
        {
            if (step != "Check")
            {
                return PretendSteps.Fine(step);
            }

            checks++;

            if (verdicts is null)
            {
                return new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "The check step failed: the agent did not say whether the check passed.",
                };
            }

            return verdicts[Math.Min(checks - 1, verdicts.Length - 1)] switch
            {
                CheckVerdict.Pass => PretendSteps.Fine(step) with { CheckVerdict = CheckVerdict.Pass },
                CheckVerdict.Blocked => new AgentStepResult
                {
                    Succeeded = false,
                    Detail = $"The check was blocked by something outside the change: check {checks} was blocked.",
                    Commit = "abcdef1234567890",
                    CheckVerdict = CheckVerdict.Blocked,
                },
                _ => new AgentStepResult
                {
                    Succeeded = false,
                    Detail = $"The check step failed: check {checks} fails.",
                    Commit = "abcdef1234567890",
                    CheckVerdict = CheckVerdict.Fail,
                },
            };
        });
    }

    /// <summary>
    /// A request at Minimal unless a test picks a level. A run with no level is Balanced, where a
    /// clean review is followed by the second reviewer's sign-off, which a test about something else
    /// does not want in its step list; the tests of that default say so with a null level.
    /// </summary>
    private protected static StartRunRequest Request(string? level = ReviewLevels.MinimalName) => new()
    {
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
        Level = level,
    };

    /// <summary>
    /// Waits for a run to reach a state the test is waiting on, rather than assuming a background
    /// task finished. It looks again each time the store is written and each time the work under
    /// way comes to rest, and gives up at <see cref="TestWaits.StuckAfter"/> if the run never gets
    /// there; a wait that moves a pretend clock also gives up on the look past
    /// <see cref="MostPollsWaited"/>.
    /// </summary>
    /// <remarks>
    /// Once no work is under way, nothing but the test can move the run, so a run that is not there
    /// and not waiting in the queue fails the test at once, saying where it stands. A run that never
    /// comes to rest fails the test that waited, with its state and the step it rests on, once
    /// <see cref="TestWaits.StuckAfter"/> has passed: nothing is written and nothing rests in that
    /// case, so only a timer wakes the wait to see it. A wait kept awake by writes sees the deadline
    /// on its next look. The hang limit is the outer net for whatever else never comes back.
    /// </remarks>
    /// <param name="clock">
    /// The fake clock the coordinator was given, when the state waited on comes of its silence watch:
    /// a fake clock fires nothing by itself, so each look moves it on by one poll, and the next look
    /// comes when the watch waits on the clock again. A wait that moves a clock fails on the look
    /// past <see cref="MostPollsWaited"/> if it has not reached the state, since such a look can
    /// come back at once.
    /// </param>
    private protected static async Task<Run> WaitUntil(
        WatchedRunStore store, string id, Func<Run, bool> ready, WaitedOnClock? clock = null)
    {
        var since = Stopwatch.StartNew();
        var looks = 0;

        while (true)
        {
            // Taken before the look, so a write or a wait made while it reads still wakes it.
            var written = store.NextWrite;
            var waitedOn = clock?.NextWait;
            var underWay = store.AllWorkUnderWay();

            // Read once, before the look: work that comes to rest while the run is read is seen on
            // the next look, so a run read mid-pass is never taken for one at rest, and the work is
            // never left out of the wait below after this look found it under way.
            var rested = underWay.IsCompleted;

            var current = store.Find(id) ?? throw new ShouldAssertException($"Run {id} is gone.");

            if (ready(current))
            {
                return current;
            }

            if (rested && current.State != RunState.Queued)
            {
                throw new ShouldAssertException(
                    $"Run {id} came to rest without getting where the test waits for it: {WhereItStands(current)}.");
            }

            if (clock is not null && ++looks > MostPollsWaited)
            {
                throw new ShouldAssertException(
                    $"Run {id} was not where the test waits for it within {MostPollsWaited} looks at the "
                    + $"pretend clock: {WhereItStands(current)}.");
            }

            // A write or a rest that has already happened wakes the wait at once, so it can keep
            // coming back without the timer ever firing. Check the deadline on every look.
            if (since.Elapsed >= TestWaits.StuckAfter)
            {
                var now = store.Find(id) ?? current;

                if (ready(now))
                {
                    return now;
                }

                throw new ShouldAssertException(
                    $"Run {id} was not where the test waits for it within {TestWaits.StuckAfter}: {WhereItStands(now)}.");
            }

            clock?.Advance(SilencePoll);

            // A queued run's pass is not under way yet, so only a write, the one that starts it, can
            // move it on. In the stuck case nothing is written and nothing rests, so the give-up time
            // is the one timer this wait has.
            var remaining = TestWaits.StuckAfter - since.Elapsed;

            try
            {
                await Task.WhenAny(new[] { written, rested ? null : underWay, waitedOn }.OfType<Task>())
                    .WaitAsync(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
            }
            catch (TimeoutException)
            {
                var now = store.Find(id) ?? current;

                throw new ShouldAssertException(
                    $"Run {id} was not where the test waits for it within {TestWaits.StuckAfter}: {WhereItStands(now)}.");
            }
        }
    }

    /// <summary>
    /// Waits for a run to reach a state, then for the work that took it there to come to rest, so
    /// whatever the test does next does not meet the end of that work.
    /// </summary>
    private protected static async Task<Run> AtRest(WatchedRunStore store, string id, Func<Run, bool> ready)
    {
        await WaitUntil(store, id, ready);
        await store.WorkUnderWay(id);

        var settled = store.Find(id) ?? throw new ShouldAssertException($"Run {id} is gone.");

        ready(settled).ShouldBeTrue($"Run {id} moved on before its work came to rest: {WhereItStands(settled)}.");

        return settled;
    }

    /// <summary>A run's state and the step it rests on, for a test that failed waiting for it.</summary>
    private protected static string WhereItStands(Run run) =>
        run.CurrentPosition is { } at
            ? $"{run.State}, at {run.Steps[at].Name} ({run.Steps[at].State}): {run.Steps[at].Detail}"
            : $"{run.State}";

    /// <summary>Waits for a run to reach its Decide step.</summary>
    private protected static Task<Run> WaitForDecide(WatchedRunStore store, string id) =>
        AtRest(store, id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

    /// <summary>Waits for a run to reach its Approve step.</summary>
    private protected static Task<Run> WaitForApprove(WatchedRunStore store, string id) =>
        AtRest(store, id, run => Step(run, "Approve").StartedAt is not null);

    /// <summary>
    /// Waits for a run to end, and for what it does after it reads as ended: the description rebuilt
    /// after landing follows the move that finishes the run.
    /// </summary>
    private protected static Task<Run> WaitForEnd(WatchedRunStore store, string id) =>
        AtRest(store, id, run => run.State.IsEnded());

    /// <summary>
    /// Waits for a run's live stream to close, which the tool does once it has written how the run
    /// stopped, and reads the run after it.
    /// </summary>
    /// <remarks>
    /// Read after the close, not beside it: a run read a moment before the close and handed back
    /// once the close was seen would be older than what the test waited for, and with many tests
    /// running side by side that moment is long enough to happen.
    /// </remarks>
    private protected static async Task<Run> WaitForClose(
        WatchedRunStore store, string id, PretendEventHub events, WaitedOnClock? clock = null)
    {
        await WaitUntil(store, id, _ => events.Closed.Contains(id), clock);

        // The close records how the run stopped; the pass's tail may still be writing.
        await Rested(store.AllWorkUnderWay(), $"Run {id} closed");

        return store.Find(id) ?? throw new ShouldAssertException($"Run {id} is gone.");
    }

    /// <summary>The setting a test changes, standing in for the settings file.</summary>
    private protected static FixedOptions<RunOptions> Limit(int runsAtOnce) =>
        new(new RunOptions { RunsAtOnce = runsAtOnce });

    /// <summary>
    /// The rounds of review a test chooses, standing in for the settings file: a run copies them onto
    /// every Review its workflow gives a bound.
    /// </summary>
    private protected static Profiles.IHowARunGoesSource Rounds(int reviewRounds) =>
        HowARunGoesSource(HowARunGoes.ShippedDefault with { ReviewRounds = reviewRounds });

    /// <summary>The silence settings a test chooses, standing in for the settings file.</summary>
    private protected static FixedOptions<RunOptions> Silence(int note, int stop, int runsAtOnce = 5) =>
        new(new RunOptions
        {
            RunsAtOnce = runsAtOnce,
            SilenceNoteMinutes = note,
            SilenceStopMinutes = stop,
        });

    /// <summary>
    /// Waits for each run to end, then discards it, which also releases its pretend working copy.
    /// </summary>
    private protected static async Task EndedAndDiscarded(
        RunCoordinator coordinator,
        WatchedRunStore store,
        params string[] ids)
    {
        foreach (var id in ids)
        {
            await WaitForEnd(store, id);
            await Discarded(coordinator, id);
        }
    }

    /// <summary>
    /// Discards a run once the pass that ended it has come to rest, when Discard no longer refuses
    /// it as still stopping. With <paramref name="cancel"/>, a run the discard refuses because it
    /// has not ended is cancelled first, and its pass waited for again.
    /// </summary>
    private protected static async Task Discarded(RunCoordinator coordinator, string id, bool cancel = false)
    {
        // A run being cleared may still be held mid-step by a stand-in, whose pass would never come
        // to rest by itself: that one is waited for only once a cancel has reached it.
        if (!cancel || coordinator.Find(id) is not { } run || run.State.IsEnded())
        {
            await coordinator.WorkUnderWay(id);
        }

        var result = await coordinator.DiscardAsync(id);

        if (cancel && result is { Succeeded: false })
        {
            await coordinator.CancelAsync(id);
            await coordinator.WorkUnderWay(id);

            result = await coordinator.DiscardAsync(id);
        }

        if (result is { Succeeded: false })
        {
            throw new ShouldAssertException($"Run {id} was not discarded: {result.Detail}");
        }

        // A discard can start what waits in the queue, so this waits for all of the coordinator.
        await Rested(coordinator.AllWorkUnderWay(), $"Run {id} was discarded");
    }

    /// <summary>
    /// Waits for all of a coordinator's or a store's work, failing the test rather than hanging it: a
    /// run a stand-in still holds never comes to rest by itself, and an endless wait stops the whole
    /// suite.
    /// </summary>
    private protected static async Task Rested(Task allWork, string what = "The test waited for its runs")
    {
        try
        {
            await allWork.WaitAsync(TestWaits.StuckAfter);
        }
        catch (TimeoutException)
        {
            throw new ShouldAssertException(
                $"{what}, but run work did not come to rest within {TestWaits.StuckAfter}: "
                + "clear any run still held, such as one the queue started, before this.");
        }
    }

    /// <summary>Clears away a run a test is done with, cancelling it first if it has not ended.</summary>
    private protected static Task Cleared(RunCoordinator coordinator, string id) => Discarded(coordinator, id, cancel: true);

    /// <summary>
    /// Waits until no run has a pass under way. A pass offers its room to the runs waiting before it
    /// finishes, and the coordinator counts a run that offer starts before the pass that started it
    /// stops counting, so a test that expects nothing to start can look the moment this returns.
    /// </summary>
    private protected static Task WaitUntilNoPassUnderWay(RunCoordinator coordinator) =>
        Rested(coordinator.AllWorkUnderWay(), "The test waited until no pass was under way");

    /// <summary>
    /// A run stored as the coordinator leaves one whose Plan ran out of the account's allowance: the
    /// step is interrupted by that event, which is what holds the queue.
    /// </summary>
    private protected static Run HoldingRun(WatchedRunStore store, string id = "aaaaaaaa")
    {
        StoredRuns.AddWithMoves(store, RunBuilder.Usual().Identified(id).Build().Succeeded(0, "Copied the repository and cut a branch.").Starting(1));

        store.Move(id, 1, StepEvent.RunOutOfAllowance, "The account's allowance ran out.").ShouldBeOfType<MoveResult.Moved>();

        return store.Find(id)!;
    }

    /// <summary>What an agent step reports when the account's allowance ran out.</summary>
    private protected static AgentStepResult RanOutOfAllowance() => new()
    {
        Succeeded = false,
        Detail = "Interrupted because the account's allowance ran out. Nothing is wrong "
            + "with the work; retry the run once the allowance resets.",
        Outcome = AgentOutcome.OutOfAllowance,
    };

    private protected static RunStep Step(Run run, string name) =>
        run.Steps.Single(step => step.Name == name);

    private protected static RunStepState State(Run run, string name) => Step(run, name).State;

    /// <summary>The agent and model the one step called <paramref name="name"/> asked for.</summary>
    private protected static (string? Agent, string? Model) AskedFor(Run run, string name) =>
        (Step(run, name).Agent, Step(run, name).Model);

    /// <summary>A registry that knows both agents, as the real one does.</summary>
    private protected static TestAgentRegistry BothAgents() =>
        new(ScriptedAgent.Saying(""), ScriptedAgent.Saying(""));

    /// <summary>Both agents available, each with its configured default.</summary>
    private protected static PretendAgentModels BothListed() =>
        new(PretendAgentModels.Claude, PretendAgentModels.Opencode);
}
