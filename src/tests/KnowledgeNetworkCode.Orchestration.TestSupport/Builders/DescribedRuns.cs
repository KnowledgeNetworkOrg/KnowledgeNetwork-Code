using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Builders;

/// <summary>
/// A run described part-way through: a step marked started or ended, as a test wants to begin from.
/// </summary>
/// <remarks>
/// Not moves. In the tool a step's state changes only by <see cref="IRunStore.Move"/>, which writes
/// these fields itself, so these live here and nowhere else. A run described with them is stored by
/// <see cref="StoredRuns.AddWithMoves"/>, which makes the real moves.
/// </remarks>
internal static class DescribedRuns
{
    public static Run Starting(this Run run, int position) =>
        run.WithStep(position, step => step with
        {
            State = RunStepState.Running,
            StartedAt = DateTimeOffset.UtcNow,
        });

    public static Run Succeeded(this Run run, int position, string detail) =>
        run.WithStep(position, step => step with
        {
            State = RunStepState.Succeeded,
            FinishedAt = DateTimeOffset.UtcNow,
            Detail = detail,
        });

    /// <summary>Marks a Check that said FAIL as having asked for a fix: a Fix and another Check follow it.</summary>
    public static Run FixRequested(this Run run, int position, string detail) =>
        run.WithStep(position, step => step with
        {
            State = RunStepState.FixRequested,
            FinishedAt = DateTimeOffset.UtcNow,
            Detail = detail,
        });

    public static Run Failed(this Run run, int position, string detail) =>
        run.WithStep(position, step => step with
        {
            State = RunStepState.Failed,
            FinishedAt = DateTimeOffset.UtcNow,
            Detail = detail,
        });

    /// <summary>Marks a step the tool's stopping cut off: an ending, not a fault.</summary>
    public static Run Interrupted(this Run run, int position, string detail) =>
        run.WithStep(position, step => step with
        {
            State = RunStepState.Interrupted,
            FinishedAt = DateTimeOffset.UtcNow,
            Detail = detail,
        });

    /// <summary>Marks a step a person cancelled on purpose: an ending, not a fault.</summary>
    public static Run Cancelled(this Run run, int position, string detail) =>
        run.WithStep(position, step => step with
        {
            State = RunStepState.Cancelled,
            FinishedAt = DateTimeOffset.UtcNow,
            Detail = detail,
        });

    /// <summary>Marks a decision a person rested the run at: still live, and not ended.</summary>
    public static Run Paused(this Run run, int position) =>
        run.WithStep(position, step => step with { State = RunStepState.Paused });
}
