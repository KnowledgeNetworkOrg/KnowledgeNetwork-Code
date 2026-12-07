using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>Steps that report whatever the test told them to, without launching anything.</summary>
internal sealed class PretendSteps(Func<Run, int, AgentStepResult> answer) : IAgentStepRunner
{
    /// <summary>Steps told apart by their name alone.</summary>
    public PretendSteps(Func<string, AgentStepResult> answer)
        : this((run, position) => answer(run.Steps[position].Name))
    {
    }

    public ConcurrentQueue<string> Ran { get; } = new();

    public ConcurrentQueue<int> RanAt { get; } = new();

    /// <summary>Each brief a step was handed, in order, so a test can read the text it saw.</summary>
    public ConcurrentQueue<TaskBrief> Briefs { get; } = new();

    public Task<AgentStepResult> RunAsync(
        Run run,
        int position,
        TaskBrief brief,
        CancellationToken cancellationToken = default,
        CancellationToken stoppingToken = default)
    {
        var step = run.Steps[position].Name;

        Ran.Enqueue(step);
        RanAt.Enqueue(position);
        Briefs.Enqueue(brief);

        return Task.FromResult(answer(run, position));
    }

    /// <summary>The positions a cancel was recorded at, in order.</summary>
    public ConcurrentQueue<int> CancelledAt { get; } = new();

    /// <summary>The commit every recorded cancel says it wrote.</summary>
    public const string CancelCommit = "cancel1234567890";

    public Task<string?> RecordCancelAsync(Run run, int position, CancellationToken cancellationToken = default)
    {
        CancelledAt.Enqueue(position);

        return Task.FromResult<string?>(CancelCommit);
    }

    public static AgentStepResult Fine(string step) => new()
    {
        Succeeded = true,
        Detail = $"The {step} step went fine.",
        Commit = "abcdef1234567890",
        SessionId = $"sess-{step}",
    };
}
