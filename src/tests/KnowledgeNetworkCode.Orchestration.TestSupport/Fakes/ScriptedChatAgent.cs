using System.Runtime.CompilerServices;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.TestSupport.Conditions;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>
/// An agent that plays a script the test wrote, and can be held, made to act or made to throw.
/// </summary>
/// <remarks>
/// Hand-written rather than a substitute because it holds state: which launch it is on, a hold to
/// be released, and every turn it was given. It never plays a lost session itself, because the
/// real engine in front of it makes that event; a lost session is a launch whose first event is a
/// failed end.
/// </remarks>
internal sealed class ScriptedChatAgent : IAgentHarness, IChatAgent
{
    private readonly object _gate = new();
    private readonly List<ChatTurn> _turns = [];
    private ScriptedChatStep[][] _launches = [];
    private int _launched;
    private TaskCompletionSource _reached = NewSignal();
    private TaskCompletionSource _release = NewSignal();

    /// <summary>Every turn the engine asked for, in the order it asked.</summary>
    public IReadOnlyList<ChatTurn> Turns
    {
        get
        {
            lock (_gate)
            {
                return [.. _turns];
            }
        }
    }

    /// <summary>Completes once a hold has been reached, so a test can wait for it.</summary>
    public Task Held
    {
        get
        {
            lock (_gate)
            {
                return _reached.Task;
            }
        }
    }

    public ScriptedChatAgent Play(params ScriptedChatStep[][] launches)
    {
        lock (_gate)
        {
            _launches = launches;
            _launched = 0;
        }

        return this;
    }

    /// <summary>Lets a held agent carry on, whether or not it has reached the hold yet.</summary>
    public void LetGo()
    {
        lock (_gate)
        {
            _release.TrySetResult();
        }
    }

    public async IAsyncEnumerable<AgentEvent> ChatAsync(
        ChatTurn turn,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ScriptedChatStep[] script;
        int launch;

        lock (_gate)
        {
            _turns.Add(turn);
            launch = _launched++;
            script = launch < _launches.Length ? _launches[launch] : [];
        }

        foreach (var step in script)
        {
            switch (step)
            {
                case ScriptedChatSend send:
                    yield return send.Event;
                    break;

                case ScriptedChatHold:
                    await WaitForReleaseAsync(cancellationToken);
                    break;

                case ScriptedChatDo action:
                    await action.Action(turn);
                    break;

                case ScriptedChatFail failure:
                    throw failure.Error;
            }
        }
    }

    public IAsyncEnumerable<AgentEvent> RunAsync(
        AgentRunRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("A scripted chat agent runs no step.");

    public Task<string> DescribeAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult("scripted-chat test");

    public static ScriptedChatStep Start(
        string? session = "session-1",
        string? model = "test-model",
        int toolCount = 1) =>
        new ScriptedChatSend(new AgentRunStarted(model, session, toolCount));

    public static ScriptedChatStep Say(string text) => new ScriptedChatSend(new AgentSaid(text));

    public static ScriptedChatStep Finish(
        AgentOutcome outcome,
        string text,
        string? session = "session-1",
        AgentUsage? usage = null,
        decimal? sizeInDollars = null) =>
        new ScriptedChatSend(new AgentRunFinished(
            outcome, text, TimeSpan.FromSeconds(1), 1, sizeInDollars, session, usage));

    public static ScriptedChatStep Hold() => new ScriptedChatHold();

    public static ScriptedChatStep Do(Func<ChatTurn, Task> action) => new ScriptedChatDo(action);

    public static ScriptedChatStep Throw(Exception error) => new ScriptedChatFail(error);

    private async Task WaitForReleaseAsync(CancellationToken cancellationToken)
    {
        Task release;

        lock (_gate)
        {
            _reached.TrySetResult();
            release = _release.Task;
        }

        await release.WaitAsync(TestWaits.StuckAfter, cancellationToken);

        lock (_gate)
        {
            _reached = NewSignal();
            _release = NewSignal();
        }
    }

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal abstract record ScriptedChatStep;

    internal sealed record ScriptedChatSend(AgentEvent Event) : ScriptedChatStep;

    internal sealed record ScriptedChatHold : ScriptedChatStep;

    internal sealed record ScriptedChatDo(Func<ChatTurn, Task> Action) : ScriptedChatStep;

    internal sealed record ScriptedChatFail(Exception Error) : ScriptedChatStep;
}
