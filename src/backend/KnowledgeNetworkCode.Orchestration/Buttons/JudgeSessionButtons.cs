using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Buttons;

/// <summary>
/// One conflict judge session's buttons, and what it pressed. A press arrives on a web server's
/// thread rather than the session's, so the state is read and written under one lock.
/// </summary>
public sealed class JudgeSessionButtons : IDisposable
{
    private readonly ButtonServer _server;
    private readonly object _gate = new();
    private readonly List<JudgeSituation> _situations = [];
    private readonly IReadOnlyList<string> _questions;

    private bool _done;
    private int _presses;
    private string? _summary;

    internal JudgeSessionButtons(
        ButtonServer server,
        string token,
        string runId,
        int session,
        string address,
        JudgeMoment moment,
        IReadOnlyList<string> questions,
        bool summarizes)
    {
        _server = server;
        Token = token;
        RunId = runId;
        Session = session;
        Address = address;
        Moment = moment;
        _questions = questions;
        Summarizes = summarizes;
    }

    public string Address { get; }

    public JudgeMoment Moment { get; }

    /// <summary>Whether this session is offered the press that writes the pull request's paragraph.</summary>
    public bool Summarizes { get; }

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

    /// <summary>The last paragraph pressed, or null when the session pressed none.</summary>
    public string? Summary
    {
        get
        {
            lock (_gate)
            {
                return _summary;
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

    /// <summary>Records that the answer left one question open, or says why it was refused.</summary>
    internal bool TryStillOpen(string? concern, string? missing, out string message)
    {
        lock (_gate)
        {
            if (_done)
            {
                message = "Not recorded: done was already pressed.";

                return false;
            }

            if (concern is null || !_questions.Contains(concern, StringComparer.Ordinal))
            {
                message = $"Not recorded: {concern} is not a question in this pause.";

                return false;
            }

            if (string.IsNullOrWhiteSpace(missing))
            {
                message = "Not recorded: say in missing what the answer did not answer.";

                return false;
            }

            if (_situations.Any(situation => situation.StillOpen == concern))
            {
                message = $"Not recorded: {concern} is already pressed.";

                return false;
            }

            _situations.Add(new JudgeSituation
            {
                Criterion = JudgeButtons.StillOpen,
                StillOpen = concern,
                Seen = missing,
                Evidence = "",
                WrittenBy = "judge",
            });

            message = $"Recorded: {concern} is still open.";

            return true;
        }
    }

    /// <summary>Records the paragraph for the pull request, or says why it was refused.</summary>
    internal bool TrySummarize(string? paragraph, out string message)
    {
        lock (_gate)
        {
            if (_done)
            {
                message = "Not recorded: done was already pressed.";

                return false;
            }

            if (string.IsNullOrWhiteSpace(paragraph))
            {
                message = "Not recorded: say in paragraph what the reviews came to.";

                return false;
            }

            _summary = paragraph.Trim();
            message = "Recorded: the paragraph for the pull request.";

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
