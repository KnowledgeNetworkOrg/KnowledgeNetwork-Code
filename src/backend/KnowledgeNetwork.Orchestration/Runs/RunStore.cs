using System.Collections.Concurrent;

namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>
/// Holds the runs this process knows about.
/// </summary>
/// <remarks>
/// In memory, by decision rather than by omission — see <see cref="Run"/>. The interface exists
/// so that swapping in something durable later is one registration, not a rewrite.
/// <para>
/// <b>That decision was superseded on 2026-09-11</b> by <c>docs/ADR-002-remembering-runs.md</c>:
/// runs are to be kept locally, because a machine shutdown with runs in flight lost which pull
/// request came from which run and where each working copy was. This is still the in-memory
/// implementation — the durable one is issue #55, and this comment is here so the class is not
/// read as stating a rule that no longer holds.
/// </para>
/// </remarks>
public interface IRunStore
{
    Run Add(Run run);

    Run? Find(string id);

    /// <summary>Every run, newest first.</summary>
    IReadOnlyList<Run> All();

    /// <summary>
    /// Replaces a run with a changed copy of itself, retrying if something else changed it first.
    /// </summary>
    /// <returns>The stored run after the change, or null if there is no such run.</returns>
    Run? Update(string id, Func<Run, Run> change);

    bool Remove(string id);
}

public sealed class RunStore : IRunStore
{
    private readonly ConcurrentDictionary<string, Run> _runs = new(StringComparer.OrdinalIgnoreCase);

    public Run Add(Run run)
    {
        _runs[run.Id] = run;

        return run;
    }

    public Run? Find(string id) => _runs.TryGetValue(id, out var run) ? run : null;

    public IReadOnlyList<Run> All() => _runs.Values.OrderByDescending(run => run.StartedAt).ToList();

    public Run? Update(string id, Func<Run, Run> change)
    {
        // A run is an immutable record, so "changing" it is replacing it. Two steps finishing at
        // the same moment would otherwise let the later write silently undo the earlier one, so
        // this retries against whatever is actually stored.
        while (true)
        {
            if (!_runs.TryGetValue(id, out var current))
            {
                return null;
            }

            var next = change(current);

            if (ReferenceEquals(next, current) || _runs.TryUpdate(id, next, current))
            {
                return next;
            }
        }
    }

    public bool Remove(string id) => _runs.TryRemove(id, out _);
}

/// <summary>Small edits to a run's steps, so callers do not rebuild the list by hand each time.</summary>
public static class RunEdits
{
    public static Run WithStep(this Run run, RunStepName name, Func<RunStep, RunStep> change) =>
        run with
        {
            Steps = [.. run.Steps.Select(step => step.Name == name ? change(step) : step)],
        };

    public static Run Starting(this Run run, RunStepName name) =>
        run.WithStep(name, step => step with
        {
            State = RunStepState.Running,
            StartedAt = DateTimeOffset.UtcNow,
        });

    public static Run Succeeded(this Run run, RunStepName name, string detail) =>
        run.WithStep(name, step => step with
        {
            State = RunStepState.Succeeded,
            FinishedAt = DateTimeOffset.UtcNow,
            Detail = detail,
        });

    public static Run Failed(this Run run, RunStepName name, string detail) =>
        run.WithStep(name, step => step with
        {
            State = RunStepState.Failed,
            FinishedAt = DateTimeOffset.UtcNow,
            Detail = detail,
        });

    /// <summary>
    /// Marks everything after a step as never going to happen.
    /// </summary>
    /// <remarks>
    /// A run that failed at step two should not leave three steps looking like they are still
    /// coming. "Skipped" and "waiting" look different on the board on purpose.
    /// </remarks>
    public static Run SkipAfter(this Run run, RunStepName name)
    {
        var reached = false;

        return run with
        {
            Steps =
            [
                .. run.Steps.Select(step =>
                {
                    if (step.Name == name)
                    {
                        reached = true;

                        return step;
                    }

                    return reached && step.State == RunStepState.Waiting
                        ? step with { State = RunStepState.Skipped }
                        : step;
                }),
            ],
        };
    }

    public static Run Noting(this Run run, RunStepName name, string detail) =>
        run.WithStep(name, step => step with { Detail = detail });
}
