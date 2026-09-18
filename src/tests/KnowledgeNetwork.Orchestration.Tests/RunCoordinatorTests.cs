using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>A working copy that is only a folder, so a run can be sequenced without a network.</summary>
internal sealed class PretendWorkspaces : IWorkspaceProvider
{
    public List<Workspace> Released { get; } = [];

    public Task<Workspace> CreateAsync(
        WorkspaceRequest request,
        CancellationToken cancellationToken = default)
    {
        var directory = Directory.CreateTempSubdirectory("kn-pretend-").FullName;

        return Task.FromResult(new Workspace
        {
            Id = "0badcafe",
            Repository = request.Repository,
            Directory = directory,
            Branch = "run/31-the-agent-steps-0badcafe",
            BaseBranch = "main",
            BaseCommit = "9f3b0cbdeadbeef0000000000000000000000000",
            CreatedAt = DateTimeOffset.UtcNow,
            CachePath = directory,
        });
    }

    public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default)
    {
        Released.Add(workspace);

        try
        {
            Directory.Delete(workspace.Directory, recursive: true);
        }
        catch (IOException)
        {
        }

        return Task.CompletedTask;
    }

    public Workspace Rebuild(
        string repository,
        string directory,
        string branch,
        string baseBranch,
        string baseCommit,
        DateTimeOffset createdAt) => new()
    {
        Id = "rebuilt0",
        Repository = repository,
        Directory = directory,
        Branch = branch,
        BaseBranch = baseBranch,
        BaseCommit = baseCommit,
        CreatedAt = createdAt,
        CachePath = directory,
    };
}

/// <summary>Steps that report whatever the test told them to, without launching anything.</summary>
internal sealed class PretendSteps(Func<string, AgentStepResult> answer) : IAgentStepRunner
{
    public ConcurrentQueue<string> Ran { get; } = new();

    public ConcurrentQueue<int> RanAt { get; } = new();

    public Task<AgentStepResult> RunAsync(
        Run run,
        int position,
        TaskBrief brief,
        string previous,
        CancellationToken cancellationToken = default)
    {
        var step = run.Steps[position].Name;

        Ran.Enqueue(step);
        RanAt.Enqueue(position);

        return Task.FromResult(answer(step));
    }

    public static AgentStepResult Fine(string step) => new()
    {
        Succeeded = true,
        Detail = $"The {step} step went fine.",
        Message = $"what {step} produced",
        Commit = "abcdef1234567890",
        SessionId = $"sess-{step}",
    };
}

/// <summary>Answers the commit questions without touching git, for tests where sequencing is the point.</summary>
internal sealed class PretendCommits : IStepCommits
{
    public const string Head = "9f3b0cbdeadbeef0000000000000000000000000";

    public Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default) =>
        Task.FromResult(Head);

    public Task<bool> AnythingChangedAsync(string directory, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);

    public Task<DiffSize> MeasureAsync(
        string directory, string from, string to, CancellationToken cancellationToken = default) =>
        Task.FromResult(DiffSize.Nothing);

    public Task<IReadOnlyList<string>> MessagesAsync(
        string directory, string from, string to, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task<string> WriteAsync(StepCommitRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(Head);

    public Task<bool> PushAsync(string directory, string branch, CancellationToken cancellationToken = default) =>
        Task.FromResult(true);
}

/// <summary>Landing that opens nothing, and remembers whether it was ever asked to.</summary>
internal sealed class PretendLanding(LandingResult? answer = null) : ILandingStep
{
    public bool WasAsked { get; private set; }

    public Task<LandingResult> RunAsync(Run run, CancellationToken cancellationToken = default)
    {
        WasAsked = true;

        return Task.FromResult(answer ?? new LandingResult
        {
            Succeeded = true,
            Detail = "Pushed the branch and opened pull request #50, carrying 1 file.",
            PullRequestNumber = 50,
            PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
        });
    }
}

/// <summary>A board that records what it was told about a run, and moves nothing.</summary>
internal sealed class PretendReporter : IRunStatusReporter
{
    public List<RunMoment> Told { get; } = [];

    public Task ReportAsync(Run run, RunMoment moment, CancellationToken cancellationToken = default)
    {
        Told.Add(moment);

        return Task.CompletedTask;
    }
}

/// <summary>An events hub that records what it was told and holds nothing, for tests that only
/// care whether the coordinator closes a run's transcript out at the right moments.</summary>
/// <remarks>
/// What actually flows through a real hub while a step runs is <c>RunEventHubTests</c> and
/// <c>AgentStepRunnerTests</c>'s business. This file's own subject is sequencing, so PretendSteps
/// stands in for the agent entirely and never calls <see cref="Publish"/> for real — only whether
/// the coordinator remembers to close and forget is worth asserting here.
/// </remarks>
internal sealed class PretendEventHub : IRunEventHub
{
    public List<string> Closed { get; } = [];

    public List<string> Forgotten { get; } = [];

    public void Publish(string runId, int position, string step, AgentEvent @event)
    {
    }

    public async IAsyncEnumerable<RunPublishedEvent> WatchAsync(
        string runId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;

        yield break;
    }

    public void Close(string runId) => Closed.Add(runId);

    public void Forget(string runId) => Forgotten.Add(runId);
}

internal sealed class PretendBriefs : ITaskBriefBuilder
{
    public Task<TaskBrief> BuildAsync(Run run, CancellationToken cancellationToken = default) =>
        Task.FromResult(new TaskBrief { Repository = run.Repository, Title = run.CardTitle });
}

/// <summary>
/// How a run walks its five steps.
/// </summary>
/// <remarks>
/// The sequencing is the whole subject here, so everything a step actually does is replaced by
/// something that reports an answer immediately. What must hold is that the steps happen in order,
/// that each is handed what the last produced, and that a failure stops the run <em>visibly</em>:
/// a step nobody will now reach has to look different from one still coming.
/// </remarks>
public sealed class RunCoordinatorTests
{
    [Fact]
    public async Task Walks_a_card_through_all_five_steps_and_ends_holding_a_pull_request()
    {
        var steps = new PretendSteps(PretendSteps.Fine);
        var landing = new PretendLanding();
        var run = await RunToCompletion(steps, landing);

        Assert.Equal(
            ["Plan", "Edit", "Check"],
            steps.Ran.ToArray());

        // Everything between prepare, the first step, and land, the last.
        Assert.Equal([1, 2, 3], steps.RanAt.ToArray());

        foreach (var step in run.Steps)
        {
            Assert.Equal(RunStepState.Succeeded, step.State);
        }

        Assert.True(landing.WasAsked);
        Assert.Equal(RunState.Finished, run.State);
        Assert.Null(run.CurrentStep);

        // The pull request is kept on the run rather than only in a sentence, because a link is
        // the one thing a person wants from a finished run and reading it out of prose is silly.
        Assert.Equal(50, run.PullRequestNumber);
        Assert.Equal("https://github.com/someone/some-repo/pull/50", run.PullRequestUrl);

        Assert.Equal("run/31-the-agent-steps-0badcafe", run.Branch);

        // Landing has to know which branch to ask GitHub to merge into, so prepare records it.
        Assert.Equal("main", run.BaseBranch);

        // Land records the commit the branch ended at, asked of the working copy rather than
        // taken from anything landing said, and no session id because it is the tool's own step.
        Assert.Equal(PretendCommits.Head, Step(run, "Land").Commit);
        Assert.Null(Step(run, "Land").SessionId);
    }

    [Fact]
    public async Task Ends_at_a_landing_that_could_not_publish_rather_than_claiming_it_finished()
    {
        var landing = new PretendLanding(new LandingResult
        {
            Succeeded = false,
            Detail = "The branch could not be pushed to GitHub, so nothing was published.",
        });

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing);

        Assert.Equal(RunStepState.Failed, State(run, "Land"));
        Assert.Equal(RunState.Failed, run.State);
        Assert.Null(run.PullRequestUrl);
        Assert.Contains("could not be pushed", Step(run, "Land").Detail);
    }

    [Fact]
    public async Task Hands_each_step_what_the_step_before_it_produced()
    {
        var handed = new ConcurrentQueue<string>();

        var steps = new RecordingSteps(handed);

        await RunToCompletion(steps);

        // Plan gets nothing, edit gets the plan, check gets the summary of the change.
        Assert.Equal(["", "what Plan produced", "what Edit produced"], handed.ToArray());
    }

    [Fact]
    public async Task Stops_at_a_failed_step_and_marks_what_will_never_happen_as_skipped()
    {
        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult
            {
                Succeeded = false,
                Detail = "The change step failed: the agent finished but changed no files.",
            }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps);

        Assert.Equal(RunStepState.Succeeded, State(run, "Plan"));
        Assert.Equal(RunStepState.Failed, State(run, "Edit"));

        // "Skipped" and "waiting" look different on purpose: a run that failed at step three must
        // not leave two steps looking like they are still coming.
        Assert.Equal(RunStepState.Skipped, State(run, "Check"));
        Assert.Equal(RunStepState.Skipped, State(run, "Land"));

        Assert.Equal(RunState.Failed, run.State);
        Assert.Contains("changed no files", Step(run, "Edit").Detail);

        // Check never ran, rather than running and being ignored.
        Assert.DoesNotContain("Check", steps.Ran);
    }

    [Fact]
    public async Task Never_asks_landing_to_publish_a_run_that_failed()
    {
        var landing = new PretendLanding();

        var steps = new PretendSteps(step => step == "Check"
            ? new AgentStepResult { Succeeded = false, Detail = "The check step failed: two tests fail." }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps, landing);

        // The step that makes work public is never even reached. Landing refuses on its own
        // account as well, but a run that failed should not get as far as asking.
        Assert.False(landing.WasAsked);
        Assert.Equal(RunStepState.Skipped, State(run, "Land"));
    }

    [Fact]
    public async Task Records_the_commit_and_session_id_a_successful_step_reported()
    {
        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine));

        var understand = Step(run, "Plan");

        Assert.Equal("abcdef1234567890", understand.Commit);
        Assert.Equal("sess-Plan", understand.SessionId);
    }

    [Fact]
    public async Task Records_the_commit_and_session_id_a_failed_step_reported_too()
    {
        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult
            {
                Succeeded = false,
                Detail = "The change step failed: the agent finished but changed no files.",
                Commit = "1234567890abcdef",
                SessionId = "sess-failed",
            }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps);

        var change = Step(run, "Edit");

        Assert.Equal("1234567890abcdef", change.Commit);
        Assert.Equal("sess-failed", change.SessionId);
    }

    [Fact]
    public async Task Reports_a_step_that_threw_as_a_failed_step_rather_than_losing_the_run()
    {
        var steps = new PretendSteps(step => step == "Plan"
            ? throw new InvalidOperationException("something unexpected")
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps);

        Assert.Equal(RunStepState.Failed, State(run, "Plan"));
        Assert.Contains("something unexpected", Step(run, "Plan").Detail);
    }

    [Fact]
    public async Task Tells_the_board_a_card_is_taken_and_then_that_it_is_ready_to_look_at()
    {
        var reporter = new PretendReporter();

        await RunToCompletion(new PretendSteps(PretendSteps.Fine), new PretendLanding(), reporter);

        // The two moments a person reading the project board cares about. Nothing says Done:
        // merging the pull request closes the issue and GitHub's own automation moves it.
        Assert.Equal([RunMoment.Started, RunMoment.PullRequestOpened], reporter.Told);
    }

    [Fact]
    public async Task Tells_the_board_a_run_failed_rather_than_that_it_is_ready_to_look_at()
    {
        var reporter = new PretendReporter();

        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult { Succeeded = false, Detail = "The change step failed." }
            : PretendSteps.Fine(step));

        await RunToCompletion(steps, new PretendLanding(), reporter);

        Assert.Equal([RunMoment.Started, RunMoment.Failed], reporter.Told);
    }

    [Fact]
    public async Task Does_not_offer_a_card_for_review_when_no_pull_request_was_opened()
    {
        var reporter = new PretendReporter();

        var landing = new PretendLanding(new LandingResult
        {
            Succeeded = true,
            Detail = "No pull request was opened, because the run ended where it started.",
        });

        await RunToCompletion(new PretendSteps(PretendSteps.Fine), landing, reporter);

        // The run finished correctly and produced nothing to read. Moving the card to a review
        // column would be an invitation to look at something that does not exist.
        Assert.Equal([RunMoment.Started], reporter.Told);
    }

    [Fact]
    public async Task Closes_the_events_hub_once_a_run_finishes()
    {
        // So a browser tab watching this run's transcript is told the story is over, rather than
        // left waiting on a live tail that will now never arrive.
        var hub = new PretendEventHub();

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), events: hub);

        Assert.Contains(run.Id, hub.Closed);
    }

    [Fact]
    public async Task Closes_the_events_hub_when_a_run_fails()
    {
        var hub = new PretendEventHub();

        var steps = new PretendSteps(step => step == "Edit"
            ? new AgentStepResult { Succeeded = false, Detail = "The change step failed." }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps, events: hub);

        Assert.Contains(run.Id, hub.Closed);
    }

    [Fact]
    public async Task Forgets_the_events_hub_once_a_run_is_discarded()
    {
        // RunToCompletion always discards the run on its way out, which is what this exercises.
        var hub = new PretendEventHub();

        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine), events: hub);

        Assert.Contains(run.Id, hub.Forgotten);
    }

    [Fact]
    public async Task A_fresh_run_carries_exactly_the_default_list()
    {
        var run = await RunToCompletion(new PretendSteps(PretendSteps.Fine));

        Assert.Equal(
            Workflow.Default.Steps.Select(step => (step.Kind, step.Name, step.Performer)),
            run.Steps.Select(step => (step.Kind, step.Name, step.Performer)));
    }

    [Fact]
    public void The_default_list_is_named_for_its_kinds_and_each_performer_follows_its_kind()
    {
        Assert.Equal(
            ["Prepare", "Plan", "Edit", "Check", "Land"],
            Workflow.Default.Steps.Select(step => step.Name));

        Assert.All(Workflow.Default.Steps, step =>
        {
            Assert.Equal(step.Kind.ToString(), step.Name);
            Assert.Equal(Workflow.PerformerOf(step.Kind), step.Performer);
        });

        Assert.Equal(RunPerformer.Agent, Workflow.PerformerOf(RunStepKind.Review));
        Assert.Null(Workflow.PerformerOf(RunStepKind.Approve));
    }

    [Fact]
    public async Task A_list_without_a_plan_runs_two_agent_steps_and_hands_edit_nothing()
    {
        var handed = new ConcurrentQueue<string>();

        var run = await RunToCompletion(
            new RecordingSteps(handed),
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land)));

        Assert.Equal(["", "what Edit produced"], handed.ToArray());
        Assert.Equal(4, run.Steps.Count);
        Assert.Equal(RunState.Finished, run.State);
    }

    [Fact]
    public async Task A_list_with_two_checks_runs_the_check_step_twice_at_its_own_positions()
    {
        var steps = new PretendSteps(PretendSteps.Fine);

        var run = await RunToCompletion(
            steps,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Check, RunStepKind.Check, RunStepKind.Land)));

        Assert.Equal(["Plan", "Check", "Check"], steps.Ran.ToArray());
        Assert.Equal([1, 2, 3], steps.RanAt.ToArray());
        Assert.Equal(RunState.Finished, run.State);
    }

    [Fact]
    public async Task A_step_of_a_kind_the_engine_cannot_run_fails_there_and_nothing_after_it_happens()
    {
        var steps = new PretendSteps(PretendSteps.Fine);
        var landing = new PretendLanding();

        var run = await RunToCompletion(
            steps,
            landing,
            workflows: new ListSource(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Land)));

        Assert.Equal(["Plan"], steps.Ran.ToArray());
        Assert.Equal(RunStepState.Failed, run.Steps[2].State);
        Assert.Equal("This tool cannot run a step of kind Review yet.", run.Steps[2].Detail);
        Assert.Equal(RunStepState.Skipped, run.Steps[3].State);
        Assert.Equal(RunStepState.Skipped, run.Steps[4].State);
        Assert.False(landing.WasAsked);
    }

    public static TheoryData<RunStepKind[]> Unrunnable() => new()
    {
        Array.Empty<RunStepKind>(),
        new[] { RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Land },
        new[] { RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Check },
        new[] { RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land },
    };

    [Theory]
    [MemberData(nameof(Unrunnable))]
    public async Task A_list_the_engine_cannot_run_is_refused_before_any_run_exists(RunStepKind[] kinds)
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(
                store, workflows: new ListSource(AgentStepRunnerTests.Kinds(kinds)));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            // A sentence a person can read, not a parameter name.
            Assert.EndsWith(".", refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task An_agent_this_tool_does_not_know_is_refused_before_any_run_exists()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo", Agent = "codex" }));

            // A sentence a person can read, naming what they asked for and what there is.
            Assert.Contains("codex", refused.Message);
            Assert.Contains("claude", refused.Message);
            Assert.Null(refused.ParamName);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public void The_default_lists_steps_get_the_stages_plan_plan_implementation_implementation_land()
    {
        Assert.Equal(
            [RunStage.Plan, RunStage.Plan, RunStage.Implementation, RunStage.Implementation, RunStage.Land],
            Workflow.Default.NewSteps().Select(step => step.Stage));
    }

    [Fact]
    public void A_fix_up_review_round_keeps_its_edit_and_check_in_the_review_stage()
    {
        var steps = Workflow.NewSteps(AgentStepRunnerTests.Kinds(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Review,
            RunStepKind.Edit,
            RunStepKind.Check,
            RunStepKind.Review,
            RunStepKind.Edit,
            RunStepKind.Check,
            RunStepKind.Land));

        Assert.Equal(
            [
                RunStage.Plan,
                RunStage.Plan,
                RunStage.PlanReview,
                RunStage.Implementation,
                RunStage.Implementation,
                RunStage.Review,
                RunStage.Review,
                RunStage.Review,
                RunStage.Land,
            ],
            steps.Select(step => step.Stage));
    }

    [Fact]
    public void A_given_stage_is_kept_when_it_is_not_earlier_than_the_step_before()
    {
        var kinds = AgentStepRunnerTests.Kinds(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land);

        var withGivenStage = kinds
            .Select((step, index) => index == 2 ? step with { Stage = RunStage.Review } : step)
            .ToList();

        var steps = Workflow.NewSteps(withGivenStage);

        Assert.Equal(RunStage.Review, steps[2].Stage);

        // The step after an explicitly given stage still takes it as "the step before", so Check
        // is carried along to Review rather than dropping back to Implementation.
        Assert.Equal(RunStage.Review, steps[3].Stage);
    }

    [Fact]
    public async Task A_list_whose_given_stages_go_backwards_is_refused_before_any_run_exists()
    {
        await WithFreshStore(async store =>
        {
            var kinds = AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land);

            var backwards = kinds
                .Select((step, index) => index switch
                {
                    2 => step with { Stage = RunStage.Review },
                    3 => step with { Stage = RunStage.Implementation },
                    _ => step,
                })
                .ToList();

            using var coordinator = NewCoordinator(store, workflows: new ListSource(backwards));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            Assert.EndsWith(".", refused.Message);
            Assert.Empty(store.All());
        });
    }

    [Fact]
    public async Task A_list_whose_last_step_is_not_in_the_land_stage_is_refused_before_any_run_exists()
    {
        await WithFreshStore(async store =>
        {
            var kinds = AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Check, RunStepKind.Land);

            var landOutOfStage = kinds
                .Select((step, index) => index == 4 ? step with { Stage = RunStage.Review } : step)
                .ToList();

            using var coordinator = NewCoordinator(store, workflows: new ListSource(landOutOfStage));

            var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                coordinator.StartAsync(new StartRunRequest { Repository = "someone/some-repo" }));

            Assert.EndsWith(".", refused.Message);
            Assert.Empty(store.All());
        });
    }

    /// <summary>
    /// Steps are addressed by position, because two steps in one run can share a name.
    /// </summary>
    [Fact]
    public void An_edit_by_position_changes_only_that_step_when_two_share_a_name()
    {
        var run = NewStoredRun() with
        {
            Steps =
            [
                new() { Name = "Prepare", Kind = RunStepKind.Prepare, Performer = RunPerformer.Tool },
                new() { Name = "Edit", Kind = RunStepKind.Edit, Performer = RunPerformer.Agent },
                new() { Name = "Edit", Kind = RunStepKind.Edit, Performer = RunPerformer.Agent },
                new() { Name = "Land", Kind = RunStepKind.Land, Performer = RunPerformer.Tool },
            ],
        };

        var edited = run.Succeeded(2, "The second one.");

        Assert.Equal(RunStepState.Waiting, edited.Steps[1].State);
        Assert.Null(edited.Steps[1].Detail);
        Assert.Equal(RunStepState.Succeeded, edited.Steps[2].State);
        Assert.Equal("The second one.", edited.Steps[2].Detail);
    }

    [Fact]
    public void Skipping_after_a_position_leaves_that_step_and_those_before_it_alone()
    {
        var run = NewStoredRun().SkipAfter(1);

        Assert.Equal(RunStepState.Waiting, run.Steps[0].State);
        Assert.Equal(RunStepState.Waiting, run.Steps[1].State);
        Assert.All(run.Steps.Skip(2), step => Assert.Equal(RunStepState.Skipped, step.State));
    }

    [Fact]
    public void The_current_position_is_the_first_step_that_has_not_succeeded()
    {
        var fresh = NewStoredRun();

        Assert.Equal(0, fresh.CurrentPosition);

        var fourDone = fresh.Succeeded(0, "a").Succeeded(1, "b").Succeeded(2, "c").Succeeded(3, "d");

        Assert.Equal(4, fourDone.CurrentPosition);
        Assert.Null(fourDone.Succeeded(4, "e").CurrentPosition);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    public void An_edit_at_a_position_outside_the_list_throws(int position)
    {
        var run = NewStoredRun();

        Assert.Throws<ArgumentOutOfRangeException>(() => run.Succeeded(position, "nowhere"));
        Assert.Throws<ArgumentOutOfRangeException>(() => run.SkipAfter(position));
    }

    /// <summary>
    /// A restart loses every working-copy handle held in memory, while the folders stay on disk.
    /// Discard has to give those folders back all the same.
    /// </summary>
    [Fact]
    public async Task Discarding_after_a_restart_releases_the_working_copy_the_run_stored()
    {
        var folder = Directory.CreateTempSubdirectory("kn-coordinator-").FullName;
        var database = Path.Combine(folder, "runs.db");

        try
        {
            var run = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                with
                {
                    Directory = Path.Combine(folder, "runs", "31-aaaaaaaa"),
                    Branch = "run/31-the-agent-steps-aaaaaaaa",
                    BaseBranch = "main",
                    BaseCommit = PretendCommits.Head,
                };

            var first = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance);

            using (NewCoordinator(first))
            {
                first.Add(run);
            }

            // A second coordinator on the same file is what the tool looks like after a restart:
            // the run is stored, but no handle to its working copy is held anywhere.
            var store = new SqliteRunStore(database, NullLogger<SqliteRunStore>.Instance);
            var workspaces = new PretendWorkspaces();

            using var after = NewCoordinator(store, workspaces: workspaces);

            Assert.True(await after.DiscardAsync(run.Id));

            var released = Assert.Single(workspaces.Released);

            Assert.Equal(run.Directory, released.Directory);
            Assert.Equal(run.Branch, released.Branch);
            Assert.Equal(run.BaseCommit, released.BaseCommit);
            Assert.Null(store.Find(run.Id));
        }
        finally
        {
            SqliteConnection.ClearAllPools();

            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public async Task Discarding_a_run_that_never_got_a_working_copy_releases_nothing()
    {
        await WithFreshStore(async store =>
        {
            var workspaces = new PretendWorkspaces();

            using var coordinator = NewCoordinator(store, workspaces: workspaces);

            var run = NewStoredRun().Failed(0, "The repository could not be copied.");

            store.Add(run);

            Assert.True(await coordinator.DiscardAsync(run.Id));

            Assert.Empty(workspaces.Released);
            Assert.Null(store.Find(run.Id));
        });
    }

    /// <summary>
    /// The startup visit that ends whatever a restart left mid-step. No agent survives a
    /// restart, so a run left "running" would otherwise sit that way forever.
    /// </summary>
    [Fact]
    public async Task Ending_interrupted_runs_fails_a_running_step_and_skips_what_comes_after_it()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter);

            var run = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Starting(1);

            store.Add(run);

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(run.Id)!;

            Assert.Equal(RunStepState.Succeeded, State(after, "Prepare"));
            Assert.Equal(RunStepState.Failed, State(after, "Plan"));
            Assert.Equal(
                "The tool was stopped before this step finished.",
                Step(after, "Plan").Detail);

            // "Skipped" and "waiting" look different on purpose: a step nobody will now reach
            // must not look like it is still coming.
            Assert.Equal(RunStepState.Skipped, State(after, "Edit"));
            Assert.Equal(RunStepState.Skipped, State(after, "Check"));
            Assert.Equal(RunStepState.Skipped, State(after, "Land"));

            // Moving a card because a machine had a bad minute is worse than leaving it where its
            // owner put it, so the board is never told about this.
            Assert.Empty(reporter.Told);
        });
    }

    [Fact]
    public async Task Ending_interrupted_runs_leaves_a_finished_run_exactly_as_it_was()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter);

            var finished = NewStoredRun()
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .Succeeded(3, "The checks passed.")
                .Succeeded(4, "Pushed the branch and opened pull request #50.") with
            {
                PullRequestNumber = 50,
                PullRequestUrl = "https://github.com/someone/some-repo/pull/50",
            };

            store.Add(finished);

            await coordinator.EndInterruptedRunsAsync();

            var after = store.Find(finished.Id)!;

            Assert.Equal(RunState.Finished, after.State);
            Assert.Equal(50, after.PullRequestNumber);
            Assert.Equal("https://github.com/someone/some-repo/pull/50", after.PullRequestUrl);

            foreach (var step in after.Steps)
            {
                Assert.Equal(RunStepState.Succeeded, step.State);
            }

            Assert.Empty(reporter.Told);
        });
    }

    [Fact]
    public async Task Ending_interrupted_runs_closes_the_transcript_of_every_stored_run()
    {
        await WithFreshStore(async store =>
        {
            var hub = new PretendEventHub();

            using var coordinator = NewCoordinator(store, events: hub);

            var running = NewStoredRun("aaaaaaaa").Starting(1);
            var finished = NewStoredRun("bbbbbbbb")
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Succeeded(2, "Made the change.")
                .Succeeded(3, "The checks passed.")
                .Succeeded(4, "Pushed the branch and opened pull request #50.");

            store.Add(running);
            store.Add(finished);

            await coordinator.EndInterruptedRunsAsync();

            Assert.Contains(running.Id, hub.Closed);
            Assert.Contains(finished.Id, hub.Closed);
        });
    }

    [Fact]
    public async Task Ending_interrupted_runs_is_safe_on_an_empty_store()
    {
        await WithFreshStore(async store =>
        {
            var reporter = new PretendReporter();

            using var coordinator = NewCoordinator(store, reporter);

            await coordinator.EndInterruptedRunsAsync();

            Assert.Empty(store.All());
            Assert.Empty(reporter.Told);
        });
    }

    private sealed class RecordingSteps(ConcurrentQueue<string> handed) : IAgentStepRunner
    {
        public Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            string previous,
            CancellationToken cancellationToken = default)
        {
            handed.Enqueue(previous);

            return Task.FromResult(PretendSteps.Fine(run.Steps[position].Name));
        }
    }

    private static async Task<Run> RunToCompletion(
        IAgentStepRunner steps,
        ILandingStep? landing = null,
        IRunStatusReporter? reporter = null,
        IRunEventHub? events = null,
        IStepCommits? commits = null,
        IWorkflowSource? workflows = null)
    {
        return await WithFreshStore(async store =>
        {
            var workspaces = new PretendWorkspaces();

            using var coordinator = new RunCoordinator(
                store,
                workspaces,
                new PretendBriefs(),
                steps,
                new TestAgentRegistry(ScriptedAgent.Saying("")),
                landing ?? new PretendLanding(),
                commits ?? new PretendCommits(),
                reporter ?? new PretendReporter(),
                events ?? new PretendEventHub(),
                workflows ?? new DefaultWorkflowSource(),
                NullLogger<RunCoordinator>.Instance);

            var started = await coordinator.StartAsync(new StartRunRequest
            {
                Repository = "someone/some-repo",
                CardNumber = 31,
                CardTitle = "The agent steps",
            });

            // The run happens on its own task, because a first clone takes minutes and nothing
            // should wait on that to draw a card. So this waits for it rather than assuming it is
            // done.
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var current = store.Find(started.Id)!;

                if (current.State is RunState.Failed or RunState.Finished)
                {
                    // Also the only place the pretend working copy gets cleaned up, which
                    // exercises discarding a run at the same time.
                    await coordinator.DiscardAsync(started.Id);

                    Assert.Single(workspaces.Released);

                    return current;
                }

                await Task.Delay(50);
            }

            throw new TimeoutException("The run never settled.");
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
        var folder = Directory.CreateTempSubdirectory("kn-coordinator-").FullName;

        try
        {
            var store = new SqliteRunStore(
                Path.Combine(folder, "runs.db"), NullLogger<SqliteRunStore>.Instance);

            return await body(store);
        }
        finally
        {
            // The pool otherwise keeps the file open and the delete below fails.
            SqliteConnection.ClearAllPools();

            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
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
    };

    /// <summary>A coordinator whose only interesting dependency is the store it is given — for
    /// tests of <see cref="RunCoordinator.EndInterruptedRunsAsync"/>, which never launches a step.</summary>
    private static RunCoordinator NewCoordinator(
        IRunStore store,
        IRunStatusReporter? reporter = null,
        IRunEventHub? events = null,
        IWorkspaceProvider? workspaces = null,
        IWorkflowSource? workflows = null) =>
        new(
            store,
            workspaces ?? new PretendWorkspaces(),
            new PretendBriefs(),
            new PretendSteps(PretendSteps.Fine),
            new TestAgentRegistry(ScriptedAgent.Saying("")),
            new PretendLanding(),
            new PretendCommits(),
            reporter ?? new PretendReporter(),
            events ?? new PretendEventHub(),
            workflows ?? new DefaultWorkflowSource(),
            NullLogger<RunCoordinator>.Instance);

    private static RunStep Step(Run run, string name) =>
        run.Steps.Single(step => step.Name == name);

    private static RunStepState State(Run run, string name) => Step(run, name).State;

    /// <summary>A workflow source that answers with a list the test chose.</summary>
    private sealed class ListSource(IReadOnlyList<WorkflowStep> steps) : IWorkflowSource
    {
        public IReadOnlyList<WorkflowStep> Steps() => steps;
    }
}
