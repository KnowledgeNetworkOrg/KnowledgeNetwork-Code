using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Buttons;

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

    private readonly List<FindingReport> _reports = [];
    private readonly List<FindingAnswer> _answers = [];

    private ReviewVerdict? _verdict;
    private CheckVerdict? _checkVerdict;
    private string? _checkLine;
    private int _presses;

    internal StepButtons(
        ButtonServer server,
        string token,
        string runId,
        int stepId,
        string address,
        ButtonSet set,
        FindingsHanded? handed)
    {
        _server = server;
        Token = token;
        RunId = runId;
        StepId = stepId;
        Address = address;
        Set = set;
        Handed = handed;
    }

    /// <summary>The full address the agent is told, <c>&lt;engine&gt;/buttons/&lt;token&gt;/mcp</c>.</summary>
    public string Address { get; }

    /// <summary>The buttons this step is offered.</summary>
    public ButtonSet Set { get; }

    /// <summary>The findings this step was handed, or null when it was handed none.</summary>
    public FindingsHanded? Handed { get; }

    /// <summary>The last valid verdict press, or null when none arrived.</summary>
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

    /// <summary>The last valid check answer, or null when none arrived.</summary>
    public CheckVerdict? CheckVerdict
    {
        get
        {
            lock (_gate)
            {
                return _checkVerdict;
            }
        }
    }

    /// <summary>The line a BLOCKED check gave, or null for every other answer.</summary>
    public string? CheckLine
    {
        get
        {
            lock (_gate)
            {
                return _checkLine;
            }
        }
    }

    /// <summary>The findings the step reported, in press order, with the last press about one kept.</summary>
    public IReadOnlyList<FindingReport> Reports
    {
        get
        {
            lock (_gate)
            {
                return [.. _reports];
            }
        }
    }

    /// <summary>The answers the step pressed, with the last press about one kept.</summary>
    public IReadOnlyList<FindingAnswer> Answers
    {
        get
        {
            lock (_gate)
            {
                return [.. _answers];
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

    /// <summary>
    /// Records a Check's answer, or returns why not: PASS and a pressed failure never stand together
    /// (#420). Decided under the same lock as <see cref="TryRecordFailure"/>, so two presses handled
    /// at once cannot both pass.
    /// </summary>
    internal string? TryRecordCheck(CheckVerdict verdict, string? line)
    {
        lock (_gate)
        {
            if (verdict == Runs.RunModel.CheckVerdict.Pass && _reports.Count > 0)
            {
                return $"Not recorded: you pressed a failure, so the check did not pass. Press {CheckButton.Name} with FAIL.";
            }

            _checkVerdict = verdict;
            _checkLine = line;

            return null;
        }
    }

    /// <summary>Records a Check's failure, or returns why not: it is refused while the last answer is PASS.</summary>
    internal string? TryRecordFailure(FindingReport report)
    {
        lock (_gate)
        {
            if (_checkVerdict == Runs.RunModel.CheckVerdict.Pass)
            {
                return $"Not recorded: your last answer is PASS. Press {CheckButton.Name} with FAIL, then press this failure again.";
            }

            Record(report);

            return null;
        }
    }

    internal void Record(FindingReport report)
    {
        lock (_gate)
        {
            var at = report.Id is { } id
                ? _reports.FindIndex(held => held.Id == id)
                : report.Failure is { } failure
                    ? _reports.FindIndex(held => held.Failure is { } heldFailure
                        && string.Equals(heldFailure.Trim(), failure.Trim(), StringComparison.Ordinal))
                    : -1;

            if (at >= 0)
            {
                _reports[at] = report;
            }
            else
            {
                _reports.Add(report);
            }
        }
    }

    internal void Record(FindingAnswer answer)
    {
        lock (_gate)
        {
            var at = _answers.FindIndex(held => held.Id == answer.Id);

            if (at >= 0)
            {
                _answers[at] = answer;
            }
            else
            {
                _answers.Add(answer);
            }
        }
    }

    /// <summary>Closes the address: a press after this is answered 404.</summary>
    public void Dispose() => _server.Close(Token);
}
