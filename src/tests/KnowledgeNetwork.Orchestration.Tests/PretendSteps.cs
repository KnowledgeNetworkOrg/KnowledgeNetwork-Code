using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>Steps that report whatever the test told them to, without launching anything.</summary>
internal sealed class PretendSteps(Func<string, AgentStepResult> answer) : IAgentStepRunner
{
    public ConcurrentQueue<string> Ran { get; } = new();

    public ConcurrentQueue<int> RanAt { get; } = new();

    public Task<AgentStepResult> RunAsync(
        Run run,
        int position,
        TaskBrief brief,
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
        Commit = "abcdef1234567890",
        SessionId = $"sess-{step}",
    };
}
