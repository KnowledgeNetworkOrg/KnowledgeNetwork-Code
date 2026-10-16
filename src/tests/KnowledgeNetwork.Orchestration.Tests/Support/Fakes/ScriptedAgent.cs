using System.Runtime.CompilerServices;
using KnowledgeNetwork.Orchestration.Agents;

namespace KnowledgeNetwork.Orchestration.Tests.Support.Fakes;

/// <summary>
/// An agent that does whatever the test tells it to, including editing the working copy.
/// </summary>
/// <remarks>
/// Standing in for the real agent is the only way to test the rules a step applies to it. What a
/// real agent produces is covered by the recording in <c>AgentEventReaderTests</c>; what the step
/// does with it is covered here.
/// </remarks>
internal sealed class ScriptedAgent(Func<AgentRunRequest, Task<IReadOnlyList<AgentEvent>>> script)
    : IAgentHarness
{
    /// <summary>Every prompt the step runner sent, so a test can check what was actually asked.</summary>
    public List<string> Prompts { get; } = [];

    /// <summary>Every request the step runner sent, so a test can check the agent and model too.</summary>
    public List<AgentRunRequest> Requests { get; } = [];

    public async IAsyncEnumerable<AgentEvent> RunAsync(
        AgentRunRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Prompts.Add(request.Prompt);
        Requests.Add(request);

        foreach (var next in await script(request))
        {
            yield return next;
        }
    }

    public Task<string> DescribeAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult("claude-code test");

    /// <summary>The effort this agent reports, null unless a test sets one.</summary>
    public string? Effort { get; init; }

    /// <summary>An agent that says something and stops, having touched nothing.</summary>
    public static ScriptedAgent Saying(
        string text,
        AgentOutcome outcome = AgentOutcome.Succeeded,
        string? sessionId = "session") =>
        new(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
            [new AgentRunFinished(outcome, text, TimeSpan.FromSeconds(2), 3, 0.1m, sessionId)]));

    /// <summary>An agent that never starts, the way a missing or broken CLI would not.</summary>
    public static ScriptedAgent ThatCannotStart(string reason) =>
        new(_ => throw new KnowledgeNetwork.Orchestration.Processes.ProcessRunException(reason));

    /// <summary>An agent that edits the working copy, the way a real one would.</summary>
    public static ScriptedAgent Editing(
        string relativePath,
        string contents,
        string text,
        AgentOutcome outcome = AgentOutcome.Succeeded) =>
        new(async request =>
        {
            var full = Path.Combine(request.WorkingDirectory, relativePath);

            Directory.CreateDirectory(Path.GetDirectoryName(full)!);

            await File.WriteAllTextAsync(full, contents);

            return [new AgentRunFinished(outcome, text, TimeSpan.FromSeconds(4), 6, 0.2m, "session")];
        });
}
