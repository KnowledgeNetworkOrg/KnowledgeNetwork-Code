namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>
/// Holds the runs this process knows about.
/// </summary>
/// <remarks>
/// Durable, since <c>docs/ADR-002-remembering-runs.md</c>: a machine shutdown with runs in
/// flight used to lose which pull request came from which run and where each working copy was,
/// so runs are kept in a SQLite file rather than in memory — <see cref="SqliteRunStore"/> is the
/// only implementation. The interface stays anyway, so that ever changing the store again is one
/// registration, not a rewrite.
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
