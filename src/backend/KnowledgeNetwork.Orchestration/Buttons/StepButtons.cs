using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Buttons;

/// <summary>
/// One step's buttons while the agent works, and what it pressed. Opening the address and closing
/// it is the step's; every press arrives here while the step waits.
/// </summary>
/// <remarks>
/// A press arrives on a web server's thread rather than the step's, so the state is read and
/// written under one lock and the step reads it only once the agent has finished.
/// </remarks>
public sealed class StepButtons : IDisposable
{
    private readonly ButtonServer _server;
    private readonly object _gate = new();

    private ReviewVerdict? _verdict;
    private int _presses;

    internal StepButtons(ButtonServer server, string token, string runId, int stepId, string address)
    {
        _server = server;
        Token = token;
        RunId = runId;
        StepId = stepId;
        Address = address;
    }

    /// <summary>The full address the agent is told, <c>&lt;engine&gt;/buttons/&lt;token&gt;/mcp</c>.</summary>
    public string Address { get; }

    /// <summary>The last valid press, or null when none arrived.</summary>
    public ReviewVerdict? Verdict
    {
        get
        {
            lock (_gate)
            {
                return _verdict;
            }
        }
    }

    /// <summary>How many presses arrived, valid or not.</summary>
    public int Presses
    {
        get
        {
            lock (_gate)
            {
                return _presses;
            }
        }
    }

    internal string Token { get; }

    internal string RunId { get; }

    internal int StepId { get; }

    internal void Pressed()
    {
        lock (_gate)
        {
            _presses++;
        }
    }

    internal void Record(ReviewVerdict verdict)
    {
        lock (_gate)
        {
            _verdict = verdict;
        }
    }

    /// <summary>Closes the address: a press after this is answered 404.</summary>
    public void Dispose() => _server.Close(Token);
}
