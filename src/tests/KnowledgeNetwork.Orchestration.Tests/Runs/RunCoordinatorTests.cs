using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>
/// How a run walks its five steps.
/// </summary>
/// <remarks>
/// The sequencing is the whole subject here, so everything a step actually does is replaced by
/// something that reports an answer immediately. What must hold is that the steps happen in order,
/// and that a failure stops the run <em>visibly</em>: a step nobody will now reach has to look
/// different from one still coming. What one step hands the next is no longer this class's business
/// — the words travel in files, read by the step runner itself.
/// </remarks>
[Collection(TestsUsingARealSqliteFile.Name)]
public sealed partial class RunCoordinatorTests
{
    // Short names for the three origins, so a run's list of steps reads a round to a line.
    private const RunStepOrigin W = RunStepOrigin.Workflow;

    private const RunStepOrigin RL = RunStepOrigin.ReviewLoop;

    private const RunStepOrigin CL = RunStepOrigin.CheckLoop;

    /// <summary>
    /// How long the coordinator's silence watch waits between its looks: a copy of the
    /// coordinator's own, which the tests cannot read.
    /// </summary>
    private static readonly TimeSpan SilencePoll = TimeSpan.FromSeconds(30);

    /// <summary>
    /// A clock move far past one look of the silence watch, for a test that moves the clock once
    /// and then checks nothing happened. Moved by exactly <see cref="SilencePoll"/>, such a test
    /// would see no look at all once the coordinator's poll grew, and would pass without proving
    /// anything. A poll longer than this move would do the same, so raise it with the poll.
    /// </summary>
    private static readonly TimeSpan WellPastALook = TimeSpan.FromMinutes(10);

    /// <summary>A list with neither a review nor an approve, so no draft pull request opens.</summary>
    private static ListSource NoReviewList() => new(WorkflowStepsBuilder.OfKinds(
        RunStepKind.Prepare,
        RunStepKind.Plan,
        RunStepKind.Edit,
        RunStepKind.Check,
        RunStepKind.Land));

    /// <summary>The list the approval tests run: a plan, the gate, then the rest.</summary>
    private static ListSource ApproveList() => new(WorkflowStepsBuilder.OfKinds(
        RunStepKind.Prepare,
        RunStepKind.Plan,
        RunStepKind.Approve,
        RunStepKind.Edit,
        RunStepKind.Check,
        RunStepKind.Land));

    /// <summary>A list with two Reviews on the workflow's list, both able to start the loop.</summary>
    private static ListSource TwoWorkflowReviews(int maxFixes = Workflow.DefaultMaxFixes) => new(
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
    private static async Task<Run> PausedAtADecide(RunCoordinator coordinator, SqliteRunStore store)
    {
        var started = await coordinator.StartAsync(Request());
        await WaitForDecide(store, started.Id);

        Assert.True((await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded);

        return store.Find(started.Id)!;
    }

    /// <summary>
    /// Pauses a run at its Decide, cancels it and retries it, as a person would, so it waits at that
    /// decision again. Built with <see cref="FlaggingOnce"/>'s steps, like <see cref="PausedAtADecide"/>.
    /// </summary>
    private static async Task<(string Id, int DecideAt)> PausedCancelledAndRetried(
        RunCoordinator coordinator, SqliteRunStore store)
    {
        var paused = await PausedAtADecide(coordinator, store);
        var decideAt = paused.Steps.ToList().FindIndex(step => step.Name == "Decide");

        // The pass that reached the decision has to come to rest before a cancel and a retry follow it.
        await WaitUntilNoneWorking(coordinator);

        Assert.True((await coordinator.CancelAsync(paused.Id))!.Succeeded);

        var retried = await coordinator.RetryAsync(paused.Id);

        Assert.True(retried!.Succeeded, retried.Detail);

        return (paused.Id, decideAt);
    }

    /// <summary>Each step from <paramref name="from"/> on, as its name, origin and round.</summary>
    private static List<(string Name, RunStepOrigin Origin, int? Round)> Marks(Run run, int from = 3) =>
        [.. run.Steps.Skip(from).Select(step => (step.Name, step.Origin, step.Round))];

    /// <summary>A run's moves as the position each was written at, from-state, event and to-state, in order.</summary>
    private static List<(int PositionWhenWritten, RunStepState From, StepEvent Event, RunStepState To)> Tuples(
        IEnumerable<StepMove> moves) =>
        [.. moves.Select(move => (move.PositionWhenWritten, move.FromState, move.Event, move.ToState))];

    private static async Task<Run> RunToCompletion(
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
        bool discard = true)
    {
        return await WithFreshStore(async store =>
        {
            var workspaces = new PretendWorkspaces();

            using var coordinator = Coordinated(
                store,
                steps,
                new PretendPersonSteps(),
                landing ?? new PretendLanding(),
                workspaces,
                workflows ?? new DefaultWorkflowSource(),
                reporter,
                events,
                commits,
                pullRequests,
                agents: agents,
                agentModels: agentModels,
                baseMerge: baseMerge,
                power: power);

            var started = await coordinator.StartAsync(request ?? Request());

            // The run happens on its own task, because a first clone takes minutes and nothing
            // should wait on that to draw a card. So this waits for it rather than assuming it is
            // done.
            var current = await WaitUntil(store, started.Id, run => run.State is RunState.Failed or RunState.Finished);

            // Normally also the only place the pretend working copy gets cleaned up, which exercises
            // discarding a run at the same time. A test that reads what the run published before any
            // discard passes false.
            if (discard)
            {
                await Discarded(coordinator, started.Id);

                Assert.Single(workspaces.Released);
            }

            return current;
        });
    }

    /// <summary>
    /// A fresh <see cref="SqliteRunStore"/> on its own temporary file, per the rule that tests
    /// never touch this machine's own <c>%LocalAppData%\KnowledgeNetwork-Code</c>.
    /// </summary>
    private static Task WithFreshStore(Func<SqliteRunStore, Task> body) =>
        WithFreshStore(async store =>
        {
            await body(store);

            return true;
        });

    private static async Task<T> WithFreshStore<T>(Func<SqliteRunStore, Task<T>> body)
    {
        var folder = new TempFolder("kn-coordinator-");

        try
        {
            var store = new SqliteRunStore(
                Path.Combine(folder.Path, "runs.db"), NullLogger<SqliteRunStore>.Instance);

            return await body(store);
        }
        finally
        {
            // The pool otherwise keeps the file open and the delete fails.
            SqliteConnection.ClearAllPools();

            folder.Dispose();
        }
    }

    private static Run NewStoredRun(string id = "aaaaaaaa") => new()
    {
        Id = id,
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
        NextStepId = Workflow.Default.Steps.Count + 1,
    };

    /// <summary>A run that walked every step and opened a pull request — what Merge acts on.</summary>
    private static Run FinishedRun() => NewStoredRun()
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
    private static Run FinishedRunWithCard(string id = "aaaaaaaa") =>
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

    /// <summary>A coordinator whose only interesting dependency is the store it is given — for
    /// tests of <see cref="RunCoordinator.EndInterruptedRunsAsync"/>, which never launches a step.</summary>
    private static RunCoordinator NewCoordinator(
        IRunStore store,
        IRunStatusReporter? reporter = null,
        IRunEventHub? events = null,
        IWorkspaceProvider? workspaces = null,
        IWorkflowSource? workflows = null,
        IStepCommits? commits = null,
        IPullRequestClient? pullRequests = null,
        IAgentHarnessRegistry? agents = null,
        IAgentModels? agentModels = null,
        IOptionsMonitor<RunOptions>? runOptions = null,
        IBranchClient? branches = null,
        IBoardStatusWriter? board = null,
        IMachinePower? power = null,
        TimeProvider? time = null)
    {
        var builder = new RunCoordinatorBuilder(store);

        if (reporter is not null)
        {
            builder.WithReporter(reporter);
        }

        if (events is not null)
        {
            builder.WithEvents(events);
        }

        if (workspaces is not null)
        {
            builder.WithWorkspaces(workspaces);
        }

        if (workflows is not null)
        {
            builder.WithWorkflows(workflows);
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

        if (runOptions is not null)
        {
            builder.WithRunOptions(runOptions);
        }

        if (branches is not null)
        {
            builder.WithBranches(branches);
        }

        if (board is not null)
        {
            builder.WithBoard(board);
        }

        if (power is not null)
        {
            builder.WithPower(power);
        }

        if (time is not null)
        {
            builder.WithTime(time);
        }

        return builder.Build();
    }

    /// <summary>
    /// A coordinator with every collaborator supplied, so a test states only the ones it cares
    /// about and the rest are the quiet stand-ins.
    /// </summary>
    private static RunCoordinator Coordinated(
        IRunStore store,
        IAgentStepRunner steps,
        IPersonStepRunner personSteps,
        ILandingStep landing,
        IWorkspaceProvider workspaces,
        IWorkflowSource workflows,
        IRunStatusReporter? reporter = null,
        IRunEventHub? events = null,
        IStepCommits? commits = null,
        IPullRequestClient? pullRequests = null,
        ILogger<RunCoordinator>? logger = null,
        IAgentHarnessRegistry? agents = null,
        IAgentModels? agentModels = null,
        ITaskBriefBuilder? briefs = null,
        IOptionsMonitor<RunOptions>? runOptions = null,
        IBaseMerge? baseMerge = null,
        IBranchClient? branches = null,
        IBoardStatusWriter? board = null,
        IMachinePower? power = null,
        TimeProvider? time = null)
    {
        var builder = new RunCoordinatorBuilder(store)
            .WithAgentSteps(steps)
            .WithPersonSteps(personSteps)
            .WithLanding(landing)
            .WithWorkspaces(workspaces)
            .WithWorkflows(workflows);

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

        if (logger is not null)
        {
            builder.WithLogger(logger);
        }

        if (agents is not null)
        {
            builder.WithAgents(agents);
        }

        if (agentModels is not null)
        {
            builder.WithAgentModels(agentModels);
        }

        if (briefs is not null)
        {
            builder.WithBriefs(briefs);
        }

        if (runOptions is not null)
        {
            builder.WithRunOptions(runOptions);
        }

        if (baseMerge is not null)
        {
            builder.WithBaseMerge(baseMerge);
        }

        if (branches is not null)
        {
            builder.WithBranches(branches);
        }

        if (board is not null)
        {
            builder.WithBoard(board);
        }

        if (power is not null)
        {
            builder.WithPower(power);
        }

        if (time is not null)
        {
            builder.WithTime(time);
        }

        return builder.Build();
    }

    /// <summary>
    /// Steps that all go fine, with each Review in turn giving the next verdict scripted, and the
    /// last one again once the script runs out.
    /// </summary>
    private static PretendSteps Reviewing(params ReviewVerdict[] verdicts)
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
    private static PretendSteps FlaggingOnce(string category = "scope", string question = "Is this too broad?")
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
    private static PretendSteps Checking(params CheckVerdict[]? verdicts)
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

    private static StartRunRequest Request() => new()
    {
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
    };

    /// <summary>
    /// Waits for a run to reach a state the test is waiting on, rather than assuming a background
    /// task finished. Throws on timeout, so a run that never settles fails loudly.
    /// </summary>
    /// <param name="clock">
    /// The fake clock the coordinator was given, when the state waited on comes of its silence watch:
    /// a fake clock fires nothing by itself, so each wait moves it on by one poll.
    /// </param>
    private static async Task<Run> WaitUntil(
        SqliteRunStore store, string id, Func<Run, bool> ready, FakeTimeProvider? clock = null)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var current = store.Find(id)!;

            if (ready(current))
            {
                return current;
            }

            clock?.Advance(SilencePoll);

            await Task.Delay(50);
        }

        throw new TimeoutException("The run never settled.");
    }

    /// <summary>Waits for a run to reach its Decide step.</summary>
    private static Task<Run> WaitForDecide(SqliteRunStore store, string id) =>
        WaitUntil(store, id, run => run.Steps.Any(step => step.Name == "Decide" && step.StartedAt is not null));

    /// <summary>Waits for a run to reach its Approve step.</summary>
    private static Task<Run> WaitForApprove(SqliteRunStore store, string id) =>
        WaitUntil(store, id, run => Step(run, "Approve").StartedAt is not null);

    /// <summary>Waits for a run to end.</summary>
    private static Task<Run> WaitForEnd(SqliteRunStore store, string id) =>
        WaitUntil(store, id, run => run.State.IsEnded());

    /// <summary>
    /// Waits for what a run does after it reads as ended: the description rebuilt after landing
    /// follows the move that finishes the run.
    /// </summary>
    private static async Task Eventually(Func<bool> done)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (done())
            {
                return;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("The run never got there.");
    }

    /// <summary>The setting a test changes, standing in for the settings file.</summary>
    private static FixedOptions<RunOptions> Limit(int runsAtOnce) =>
        new(new RunOptions { RunsAtOnce = runsAtOnce });

    /// <summary>
    /// The rounds of review a test chooses, standing in for the settings file: a run copies them onto
    /// every Review its workflow gives a bound.
    /// </summary>
    private static FixedOptions<RunOptions> Rounds(int reviewRounds) =>
        new(new RunOptions { RunsAtOnce = 5, ReviewRounds = reviewRounds });

    /// <summary>The silence settings a test chooses, standing in for the settings file.</summary>
    private static FixedOptions<RunOptions> Silence(int note, int stop, int runsAtOnce = 5) =>
        new(new RunOptions
        {
            RunsAtOnce = runsAtOnce,
            SilenceNoteMinutes = note,
            SilenceStopMinutes = stop,
        });

    /// <summary>A coordinator for the queue's tests: its own steps, and the limit of runs the test chose.</summary>
    private static RunCoordinator Limited(
        SqliteRunStore store,
        IAgentStepRunner steps,
        IOptionsMonitor<RunOptions> runOptions,
        IRunStatusReporter? reporter = null,
        IRunEventHub? events = null,
        IWorkflowSource? workflows = null) =>
        Coordinated(
            store, steps, new PretendPersonSteps(), new PretendLanding(), new PretendWorkspaces(),
            workflows ?? new DefaultWorkflowSource(), reporter, events, runOptions: runOptions);

    /// <summary>
    /// Waits for each run to end, then discards it, which also releases its pretend working copy.
    /// </summary>
    private static async Task EndedAndDiscarded(
        RunCoordinator coordinator,
        SqliteRunStore store,
        params string[] ids)
    {
        foreach (var id in ids)
        {
            await WaitForEnd(store, id);
            await Discarded(coordinator, id);
        }
    }

    /// <summary>
    /// Discards a run, retrying while the pass that ended it is still unwinding, when Discard
    /// refuses for a moment. With <paramref name="cancel"/>, a run not yet ended is cancelled first.
    /// </summary>
    private static async Task Discarded(RunCoordinator coordinator, string id, bool cancel = false)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (await coordinator.DiscardAsync(id) is null or { Succeeded: true })
            {
                return;
            }

            if (cancel)
            {
                await coordinator.CancelAsync(id);
            }

            await Task.Delay(50);
        }

        Assert.Fail($"Run {id} was never discarded.");
    }

    /// <summary>Clears away a run a test is done with, cancelling it first if it has not ended.</summary>
    private static Task Cleared(RunCoordinator coordinator, string id) => Discarded(coordinator, id, cancel: true);

    /// <summary>
    /// Waits until no run holds a slot, then a moment longer: a pass gives its slot up and only then
    /// offers it to the runs waiting, so a test that expects nothing to start has to let that offer
    /// be made before it looks.
    /// </summary>
    private static async Task WaitUntilNoneWorking(RunCoordinator coordinator)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (coordinator.Queue().Working == 0)
            {
                await Task.Delay(200);

                return;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("A run kept its slot.");
    }

    /// <summary>
    /// A run stored as the coordinator leaves one whose Plan ran out of the account's allowance: the
    /// step is interrupted by that event, which is what holds the queue.
    /// </summary>
    private static Run HoldingRun(SqliteRunStore store, string id = "aaaaaaaa")
    {
        StoredRuns.AddWithMoves(store, NewStoredRun(id).Succeeded(0, "Copied the repository and cut a branch.").Starting(1));

        Assert.IsType<MoveResult.Moved>(
            store.Move(id, 1, StepEvent.RunOutOfAllowance, "The account's allowance ran out."));

        return store.Find(id)!;
    }

    /// <summary>What an agent step reports when the account's allowance ran out.</summary>
    private static AgentStepResult RanOutOfAllowance() => new()
    {
        Succeeded = false,
        Detail = "Interrupted because the account's allowance ran out. Nothing is wrong "
            + "with the work; retry the run once the allowance resets.",
        Outcome = AgentOutcome.OutOfAllowance,
    };

    private static RunStep Step(Run run, string name) =>
        run.Steps.Single(step => step.Name == name);

    private static RunStepState State(Run run, string name) => Step(run, name).State;

    /// <summary>The agent and model the one step called <paramref name="name"/> asked for.</summary>
    private static (string? Agent, string? Model) AskedFor(Run run, string name) =>
        (Step(run, name).Agent, Step(run, name).Model);

    /// <summary>A registry that knows both agents, as the real one does.</summary>
    private static TestAgentRegistry BothAgents() =>
        new(ScriptedAgent.Saying(""), ScriptedAgent.Saying(""));

    /// <summary>Both agents available, each with its configured default.</summary>
    private static PretendAgentModels BothListed() =>
        new(PretendAgentModels.Claude, PretendAgentModels.Opencode);
}
