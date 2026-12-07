using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.Runs.Storage;

/// <summary>What is known when a judge session begins.</summary>
public sealed record JudgeSessionStart
{
    public required string RunId { get; init; }

    public required JudgeMoment Moment { get; init; }

    public RunStepOrigin? Loop { get; init; }

    public int? Round { get; init; }

    public required int StepId { get; init; }

    public required int StepAttempt { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required string Agent { get; init; }

    public string? Model { get; init; }

    public string? Effort { get; init; }
}

/// <summary>
/// Everything a judge session knows when it ends. The cost fields come from the closing event; a
/// session that never closed leaves them null.
/// </summary>
public sealed record JudgeSessionEnd
{
    public required DateTimeOffset FinishedAt { get; init; }

    public required JudgeSessionOutcome Outcome { get; init; }

    public IReadOnlyList<JudgeSituation> Situations { get; init; } = [];

    public IReadOnlyList<string> FilesLeft { get; init; } = [];

    public IReadOnlyList<string> FilesPutBack { get; init; } = [];

    /// <summary>The paragraph the session pressed for the pull request, or null when it wrote none.</summary>
    public string? Summary { get; init; }

    public int? Turns { get; init; }

    public long? DurationMs { get; init; }

    public decimal? SizeInDollars { get; init; }

    public AgentUsage? Usage { get; init; }
}

/// <summary>One judge session as the store holds it.</summary>
public sealed record JudgeSession
{
    public required string RunId { get; init; }

    public required int Number { get; init; }

    public required JudgeMoment Moment { get; init; }

    public RunStepOrigin? Loop { get; init; }

    public int? Round { get; init; }

    public required int StepId { get; init; }

    public required int StepAttempt { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    public required string Agent { get; init; }

    public string? Model { get; init; }

    public string? Effort { get; init; }

    public JudgeSessionOutcome? Outcome { get; init; }

    public IReadOnlyList<JudgeSituation> Situations { get; init; } = [];

    public IReadOnlyList<string> FilesLeft { get; init; } = [];

    public IReadOnlyList<string> FilesPutBack { get; init; } = [];

    /// <summary>The paragraph the session pressed for the pull request, or null when it wrote none.</summary>
    public string? Summary { get; init; }

    public int? Turns { get; init; }

    public long? DurationMs { get; init; }

    public decimal? SizeInDollars { get; init; }

    public AgentUsage? Usage { get; init; }
}

/// <summary>The rows of the <c>JudgeSessions</c> table (<c>RUN_STORE_DESIGN.md</c> §19).</summary>
public interface IJudgeSessions
{
    /// <summary>Inserts a session with no outcome yet, and hands back its number in the run.</summary>
    int Begin(JudgeSessionStart start);

    /// <summary>Completes a session once. A second completion is refused by the database.</summary>
    void Complete(string runId, int number, JudgeSessionEnd end);

    /// <summary>Whether a session already ran, in any outcome, for the same moment, step and attempt.</summary>
    bool Has(string runId, JudgeMoment moment, int stepId, int attempt);

    IReadOnlyList<JudgeSession> Of(string runId);

    /// <summary>Marks every session with no outcome <see cref="JudgeSessionOutcome.Dropped"/>.</summary>
    void DropUnfinished();
}

/// <summary>The judge sessions as the pull request's words read them, over the store's rows.</summary>
public sealed class JudgeSessionList(IJudgeSessions sessions) : IJudgeSessionList
{
    public IReadOnlyList<JudgeSessionSummary> Of(string runId) =>
        [.. sessions.Of(runId).Select(session => new JudgeSessionSummary
        {
            Number = session.Number,
            StepId = session.StepId,
            StepAttempt = session.StepAttempt,
            Round = session.Round,
            Moment = session.Moment,
            Outcome = session.Outcome,
            Model = session.Model,
            Effort = session.Effort,
            Summary = session.Summary,
            Situations = session.Situations,
            FilesLeft = session.FilesLeft,
            FilesPutBack = session.FilesPutBack,
        })];
}
