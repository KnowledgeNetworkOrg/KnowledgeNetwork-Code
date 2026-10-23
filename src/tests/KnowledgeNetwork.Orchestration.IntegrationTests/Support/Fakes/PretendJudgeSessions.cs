using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Fakes;

/// <summary>The judge's sessions in memory, numbered from one for each run.</summary>
internal sealed class PretendJudgeSessions : IJudgeSessions
{
    private readonly Lock _gate = new();
    private readonly List<JudgeSession> _sessions = [];

    public int Begin(JudgeSessionStart start)
    {
        lock (_gate)
        {
            var number = _sessions.Count(session => session.RunId == start.RunId) + 1;

            _sessions.Add(new JudgeSession
            {
                RunId = start.RunId,
                Number = number,
                Moment = start.Moment,
                Loop = start.Loop,
                Round = start.Round,
                StepId = start.StepId,
                StepAttempt = start.StepAttempt,
                StartedAt = start.StartedAt,
                Agent = start.Agent,
                Model = start.Model,
                Effort = start.Effort,
            });

            return number;
        }
    }

    public void Complete(string runId, int number, JudgeSessionEnd end)
    {
        lock (_gate)
        {
            var at = _sessions.FindIndex(session =>
                session.RunId == runId && session.Number == number);

            if (at < 0)
            {
                return;
            }

            _sessions[at] = _sessions[at] with
            {
                FinishedAt = end.FinishedAt,
                Outcome = end.Outcome,
                Situations = end.Situations,
                FilesLeft = end.FilesLeft,
                FilesPutBack = end.FilesPutBack,
                Turns = end.Turns,
                DurationMs = end.DurationMs,
                ModelMs = end.ModelMs,
                SizeInDollars = end.SizeInDollars,
                InputTokens = end.InputTokens,
                OutputTokens = end.OutputTokens,
                CacheReadTokens = end.CacheReadTokens,
                CacheWriteTokens = end.CacheWriteTokens,
                ReasoningTokens = end.ReasoningTokens,
            };
        }
    }

    public bool Has(string runId, JudgeMoment moment, int stepId, int attempt)
    {
        lock (_gate)
        {
            return _sessions.Any(session =>
                session.RunId == runId
                && session.Moment == moment
                && session.StepId == stepId
                && session.StepAttempt == attempt);
        }
    }

    public IReadOnlyList<JudgeSession> Of(string runId)
    {
        lock (_gate)
        {
            return [.. _sessions.Where(session => session.RunId == runId)];
        }
    }

    public void DropUnfinished()
    {
        lock (_gate)
        {
            for (var at = 0; at < _sessions.Count; at++)
            {
                if (_sessions[at].Outcome is null)
                {
                    _sessions[at] = _sessions[at] with { Outcome = JudgeSessionOutcome.Dropped };
                }
            }
        }
    }
}
