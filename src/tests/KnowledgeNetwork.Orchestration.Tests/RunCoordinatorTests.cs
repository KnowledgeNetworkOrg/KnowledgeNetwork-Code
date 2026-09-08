using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>A working copy that is only a folder, so a run can be sequenced without a network.</summary>
internal sealed class PretendWorkspaces : IWorkspaceProvider
{
    public List<string> Released { get; } = [];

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
        Released.Add(workspace.Id);

        try
        {
            Directory.Delete(workspace.Directory, recursive: true);
        }
        catch (IOException)
        {
        }

        return Task.CompletedTask;
    }
}

/// <summary>Steps that report whatever the test told them to, without launching anything.</summary>
internal sealed class PretendSteps(Func<RunStepName, AgentStepResult> answer) : IAgentStepRunner
{
    public ConcurrentQueue<RunStepName> Ran { get; } = new();

    public Task<AgentStepResult> RunAsync(
        Run run,
        RunStepName step,
        TaskBrief brief,
        string previous,
        CancellationToken cancellationToken = default)
    {
        Ran.Enqueue(step);

        return Task.FromResult(answer(step));
    }

    public static AgentStepResult Fine(RunStepName step) => new()
    {
        Succeeded = true,
        Detail = $"The {step} step went fine.",
        Message = $"what {step} produced",
        Commit = "abcdef1234567890",
    };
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
    public async Task Walks_a_card_through_prepare_and_the_three_agent_steps()
    {
        var steps = new PretendSteps(PretendSteps.Fine);
        var run = await RunToCompletion(steps);

        Assert.Equal(
            [RunStepName.Understand, RunStepName.Change, RunStepName.Check],
            steps.Ran.ToArray());

        foreach (var name in (RunStepName[])[RunStepName.Prepare, RunStepName.Understand, RunStepName.Change, RunStepName.Check])
        {
            Assert.Equal(RunStepState.Succeeded, State(run, name));
        }

        // Landing is not built. It stays visibly unreached rather than quietly finished, and says
        // so, because a run board is only worth anything if a step nobody has got to is visible.
        Assert.Equal(RunStepState.Waiting, State(run, RunStepName.Land));
        Assert.Contains("not built", Step(run, RunStepName.Land).Detail);

        Assert.Equal(RunStepName.Land, run.CurrentStep);
        Assert.Equal("run/31-the-agent-steps-0badcafe", run.Branch);
    }

    [Fact]
    public async Task Hands_each_step_what_the_step_before_it_produced()
    {
        var handed = new ConcurrentQueue<string>();

        var steps = new RecordingSteps(handed);

        await RunToCompletion(steps);

        // Understand gets nothing, change gets the plan, check gets the summary of the change.
        Assert.Equal(["", "what Understand produced", "what Change produced"], handed.ToArray());
    }

    [Fact]
    public async Task Stops_at_a_failed_step_and_marks_what_will_never_happen_as_skipped()
    {
        var steps = new PretendSteps(step => step == RunStepName.Change
            ? new AgentStepResult
            {
                Succeeded = false,
                Detail = "The change step failed: the agent finished but changed no files.",
            }
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps);

        Assert.Equal(RunStepState.Succeeded, State(run, RunStepName.Understand));
        Assert.Equal(RunStepState.Failed, State(run, RunStepName.Change));

        // "Skipped" and "waiting" look different on purpose: a run that failed at step three must
        // not leave two steps looking like they are still coming.
        Assert.Equal(RunStepState.Skipped, State(run, RunStepName.Check));
        Assert.Equal(RunStepState.Skipped, State(run, RunStepName.Land));

        Assert.Equal(RunState.Failed, run.State);
        Assert.Contains("changed no files", Step(run, RunStepName.Change).Detail);

        // Check never ran, rather than running and being ignored.
        Assert.DoesNotContain(RunStepName.Check, steps.Ran);
    }

    [Fact]
    public async Task Reports_a_step_that_threw_as_a_failed_step_rather_than_losing_the_run()
    {
        var steps = new PretendSteps(step => step == RunStepName.Understand
            ? throw new InvalidOperationException("something unexpected")
            : PretendSteps.Fine(step));

        var run = await RunToCompletion(steps);

        Assert.Equal(RunStepState.Failed, State(run, RunStepName.Understand));
        Assert.Contains("something unexpected", Step(run, RunStepName.Understand).Detail);
    }

    private sealed class RecordingSteps(ConcurrentQueue<string> handed) : IAgentStepRunner
    {
        public Task<AgentStepResult> RunAsync(
            Run run,
            RunStepName step,
            TaskBrief brief,
            string previous,
            CancellationToken cancellationToken = default)
        {
            handed.Enqueue(previous);

            return Task.FromResult(PretendSteps.Fine(step));
        }
    }

    private static async Task<Run> RunToCompletion(IAgentStepRunner steps)
    {
        var store = new RunStore();
        var workspaces = new PretendWorkspaces();

        using var coordinator = new RunCoordinator(
            store,
            workspaces,
            new PretendBriefs(),
            steps,
            NullLogger<RunCoordinator>.Instance);

        var started = await coordinator.StartAsync(new StartRunRequest
        {
            Repository = "someone/some-repo",
            CardNumber = 31,
            CardTitle = "The agent steps",
        });

        // The run happens on its own task, because a first clone takes minutes and nothing should
        // wait on that to draw a card. So this waits for it rather than assuming it is done.
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var current = store.Find(started.Id)!;

            if (current.State is RunState.Failed || current.CurrentStep is null or RunStepName.Land)
            {
                // Also the only place the pretend working copy gets cleaned up, which exercises
                // discarding a run at the same time.
                await coordinator.DiscardAsync(started.Id);

                Assert.Single(workspaces.Released);

                return current;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("The run never settled.");
    }

    private static RunStep Step(Run run, RunStepName name) =>
        run.Steps.Single(step => step.Name == name);

    private static RunStepState State(Run run, RunStepName name) => Step(run, name).State;
}
