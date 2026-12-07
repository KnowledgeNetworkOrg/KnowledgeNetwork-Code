namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>
/// One attempt at a run while it is under way in this process: its own cancellation source, the
/// background work it is doing, and whether a person is cancelling it.
/// </summary>
/// <remarks>
/// The source is linked to the coordinator's stop token, so the tool stopping still reaches every
/// run while a cancel reaches only its own. The token is read once, here, and handed on as a
/// value, because a run still unwinding reads it and a disposed source's token throws (#160).
/// <see cref="Cancelling"/> and <see cref="Settled"/> change only under a lock on the attempt.
/// </remarks>
public sealed class LiveAttempt
{
    public LiveAttempt(CancellationToken stopping)
    {
        Source = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        Token = Source.Token;
    }

    public CancellationTokenSource Source { get; }

    public CancellationToken Token { get; }

    /// <summary>The run's background work, or a finished task when it is waiting for a person.</summary>
    public Task Work { get; set; } = Task.CompletedTask;

    /// <summary>A person is cancelling this attempt, so landing must not start.</summary>
    public bool Cancelling { get; set; }

    /// <summary>The attempt is over and its source disposed, so nothing may cancel it now.</summary>
    public bool Settled { get; set; }

    /// <summary>
    /// An end-of-run judge session is running inside this pass. A retry, discard or merge stops it
    /// and waits for the pass before going on (ADR-014 §2, decision 4).
    /// </summary>
    public bool JudgingAfterEnd { get; set; }
}
