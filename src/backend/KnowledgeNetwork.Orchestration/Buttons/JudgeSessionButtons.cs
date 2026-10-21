using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.Buttons;

/// <summary>
/// One conflict judge session's buttons, and what it pressed. A press arrives on a web server's
/// thread rather than the session's, so the state is read and written under one lock.
/// </summary>
public sealed class JudgeSessionButtons : IDisposable
{
    private readonly ButtonServer _server;
    private readonly object _gate = new();
    private readonly List<JudgeSituation> _situations = [];

    private bool _done;
    private int _presses;

    internal JudgeSessionButtons(
        ButtonServer server, string token, string runId, int session, string address, JudgeMoment moment)
    {
        _server = server;
        Token = token;
        RunId = runId;
        Session = session;
        Address = address;
        Moment = moment;
    }

    public string Address { get; }

    public JudgeMoment Moment { get; }

    public IReadOnlyList<JudgeSituation> Situations
    {
        get
        {
            lock (_gate)
            {
                return [.. _situations];
            }
        }
    }

    public bool Done
    {
        get
        {
            lock (_gate)
            {
                return _done;
            }
        }
    }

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

    internal int Session { get; }

    internal void Pressed()
    {
        lock (_gate)
        {
            _presses++;
        }
    }

    /// <summary>Records one report press, or says why it was refused.</summary>
    internal bool TryReport(
        string? criterion,
        string? seen,
        string? evidence,
        string? proposedName,
        out string message)
    {
        lock (_gate)
        {
            if (_done)
            {
                message = "Not recorded: done was already pressed.";

                return false;
            }

            if (criterion is null || !JudgeCriteria.Holds(criterion))
            {
                message = $"Not recorded: criterion must be one of {string.Join(", ", JudgeCriteria.Ids)}.";

                return false;
            }

            if (criterion == "other" && string.IsNullOrWhiteSpace(proposedName))
            {
                message = "Not recorded: other needs a proposedName.";

                return false;
            }

            _situations.Add(new JudgeSituation
            {
                Criterion = criterion,
                ProposedName = criterion == "other" ? proposedName : null,
                Seen = seen ?? "",
                Evidence = evidence ?? "",
                WrittenBy = "judge",
            });

            message = $"Recorded: {criterion}.";

            return true;
        }
    }

    /// <summary>Records one question to the person, or says why it was refused.</summary>
    internal bool TryAsk(
        string? criterion,
        string? seen,
        string? evidence,
        string? question,
        out string message)
    {
        lock (_gate)
        {
            if (_done)
            {
                message = "Not recorded: done was already pressed.";

                return false;
            }

            if (criterion is null || !JudgeCriteria.Holds(criterion))
            {
                message = $"Not recorded: criterion must be one of {string.Join(", ", JudgeCriteria.Ids)}.";

                return false;
            }

            if (string.IsNullOrWhiteSpace(question))
            {
                message = "Not recorded: say in question what you are asking the person.";

                return false;
            }

            _situations.Add(new JudgeSituation
            {
                Criterion = criterion,
                Seen = seen ?? "",
                Evidence = evidence ?? "",
                WrittenBy = "judge",
                Asked = true,
                Question = question,
            });

            message = $"Recorded: asked the person about {criterion}.";

            return true;
        }
    }

    /// <summary>Marks the session finished, or says it already was.</summary>
    internal bool TryDone(out string message)
    {
        lock (_gate)
        {
            if (_done)
            {
                message = "Not recorded: done was already pressed.";

                return false;
            }

            _done = true;
            message = "Recorded: done.";

            return true;
        }
    }

    /// <summary>Closes the address: a press after this is answered 404.</summary>
    public void Dispose() => _server.Close(Token);
}
