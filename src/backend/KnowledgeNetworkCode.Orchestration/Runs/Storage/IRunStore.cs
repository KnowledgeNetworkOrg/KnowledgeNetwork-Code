using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;

namespace KnowledgeNetworkCode.Orchestration.Runs.Storage;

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
    /// <summary>
    /// Stores a new run, every step of it waiting, and, unless told not to, makes its first move: the
    /// prepare step starts.
    /// </summary>
    /// <param name="start">
    /// False stores the run with no move, so every step stays waiting and the run is queued
    /// (#200): its prepare starts later by an ordinary
    /// <see cref="StepEvent.Start"/>.
    /// </param>
    /// <returns>The run as stored, with its first step running unless <paramref name="start"/> is false.</returns>
    /// <exception cref="ArgumentException">
    /// The run has no steps, a step that is not waiting, or a first step that a person performs.
    /// </exception>
    Run Add(Run run, bool start = true);

    Run? Find(string id);

    /// <summary>Every run, newest first.</summary>
    IReadOnlyList<Run> All();

    /// <summary>
    /// The folder every stored run owns, including a run whose steps cannot be read.
    /// </summary>
    /// <remarks>
    /// Read by the startup sweep, which must not delete a folder that only looks unowned because
    /// its row could not be read. This reads the one column and never parses the step list.
    /// </remarks>
    IReadOnlyList<string> Directories();

    /// <summary>
    /// Replaces a run with a changed copy of itself, for every change that moves no step: waiting
    /// steps inserted, dropped or replaced directly after the last step that has left waiting, a
    /// person's step marked reached, a sentence, a commit, a pull request. A step that has left
    /// waiting keeps its attempt, starting point, start time and finish time: only a move changes
    /// those.
    /// </summary>
    /// <remarks>
    /// A change to the list rides the move of the last step that has left waiting
    /// (<see cref="Move"/>'s other changes), or is a write of its own between steps (this method):
    /// nothing running, and the step after the last one that has left waiting has no start time
    /// yet. A person's step marked reached has one, so once it is reached the list is not redrawn
    /// here. Only a waiting step a loop added is dropped, never a workflow step, Land included
    /// (ADR-009 §1).
    /// </remarks>
    /// <returns>The stored run after the change, or null if there is no such run.</returns>
    /// <exception cref="InvalidOperationException">
    /// The change moved a step's state, or changed the attempt, starting point, start time or
    /// finish time of a step that is not waiting, which only <see cref="Move"/> does; or it added,
    /// dropped or replaced a step anywhere but directly after the last step that has left waiting,
    /// or while a step runs or the next one has begun; or it dropped a workflow step or a step that
    /// is not waiting.
    /// </exception>
    Run? Update(string id, Func<Run, Run> change);

    /// <summary>
    /// Moves one step by an event, if <see cref="StepMoveTable"/> allows it, and records the move.
    /// A move that begins a step, or answers one, is refused too while any step before it is not
    /// done.
    /// </summary>
    /// <remarks>
    /// The one way a step's state changes (ADR-009 §4). The step is read, the move checked, the step
    /// written and the move appended, in one write transaction.
    /// </remarks>
    /// <param name="detail">
    /// The step's sentence, for a move that ends it; ignored by <see cref="StepEvent.Start"/>,
    /// <see cref="StepEvent.Pause"/>, <see cref="StepEvent.Resume"/> and <see cref="StepEvent.Retry"/>.
    /// Null keeps the sentence the step already has.
    /// </param>
    /// <param name="startCommit">
    /// The commit the working copy stood at, for a move to <see cref="RunStepState.Running"/>; ignored
    /// for any other.
    /// </param>
    /// <param name="otherChanges">
    /// Anything else to write with the move — the step's commit, the pull request, the branch, the
    /// steps its loop adds or drops directly after it — which must leave every step's state as it
    /// is.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="otherChanges"/> changed a step's state; added, dropped or replaced a step
    /// anywhere but directly after the moved step while it is the last step that has left waiting,
    /// so never on a move back to waiting; or dropped a workflow step or a step that is not
    /// waiting.
    /// </exception>
    MoveResult Move(
        string id,
        int position,
        StepEvent @event,
        string? detail = null,
        string? startCommit = null,
        Func<Run, Run>? otherChanges = null);

    /// <summary>
    /// Moves several steps in one write, in list order, and records each move (ADR-013 §5).
    /// </summary>
    /// <remarks>
    /// The moves are checked and applied one after another, so the second Review of a pair may start
    /// while the first still runs. The other changes are applied once, after every move, and may add
    /// or drop steps only directly after the last step that has left waiting, so a round's added
    /// steps follow its later reviewer even when only the earlier one was retried. Cost rows are
    /// written in the same transaction, so a round's two endings and what they spent cannot be
    /// recorded apart.
    /// </remarks>
    /// <returns>The run as written, or the run and reason the first refused move gave.</returns>
    MoveResult MoveAll(
        string id,
        IReadOnlyList<StepMoveWrite> moves,
        Func<Run, Run>? otherChanges = null,
        IReadOnlyList<StepCost>? costs = null);

    /// <summary>A run's moves, in the order they happened. Empty for a run with none, or none at all.</summary>
    IReadOnlyList<StepMove> Moves(string id);

    bool Remove(string id);
}
