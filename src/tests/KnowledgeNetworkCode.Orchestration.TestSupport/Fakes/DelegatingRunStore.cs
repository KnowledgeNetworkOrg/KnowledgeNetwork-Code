using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>An <see cref="IRunStore"/> that hands every member to another store, so a stand-in over it changes only what it must.</summary>
internal abstract class DelegatingRunStore(IRunStore inner) : IRunStore
{
    /// <summary>The store this one hands its members to, which a builder looks through to find the one under every stand-in.</summary>
    public IRunStore Inner { get; } = inner;

    public virtual Run Add(Run run, bool start = true) => Inner.Add(run, start);

    public virtual Run? Find(string id) => Inner.Find(id);

    public virtual IReadOnlyList<Run> All() => Inner.All();

    public virtual IReadOnlyList<string> Directories() => Inner.Directories();

    public virtual Run? Update(string id, Func<Run, Run> change) => Inner.Update(id, change);

    public virtual MoveResult Move(
        string id,
        int at,
        StepEvent @event,
        string? detail = null,
        string? startCommit = null,
        Func<Run, Run>? otherChanges = null) =>
        Inner.Move(id, at, @event, detail, startCommit, otherChanges);

    public virtual MoveResult MoveAll(
        string id,
        IReadOnlyList<StepMoveWrite> moves,
        Func<Run, Run>? otherChanges = null,
        IReadOnlyList<StepCost>? costs = null) =>
        Inner.MoveAll(id, moves, otherChanges, costs);

    public virtual IReadOnlyList<StepMove> Moves(string id) => Inner.Moves(id);

    public virtual bool Remove(string id) => Inner.Remove(id);
}
