using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>A member of <see cref="DelegatingRunStore"/> that a stand-in does not change still reaches the store it wraps.</summary>
public sealed class IRunStoreTests
{
    [Fact]
    public void All_NotOverridden_PassesToInner()
    {
        var inner = new RecordingStore();
        var store = new PassThrough(inner);

        store.All();

        Assert.True(inner.Alled);
    }

    private sealed class PassThrough(IRunStore inner) : DelegatingRunStore(inner);

    private sealed class RecordingStore : IRunStore
    {
        public bool Alled { get; private set; }

        public Run Add(Run run, bool start = true) => throw new NotSupportedException();

        public Run? Find(string id) => null;

        public IReadOnlyList<Run> All()
        {
            Alled = true;

            return [];
        }

        public IReadOnlyList<string> Directories() => [];

        public Run? Update(string id, Func<Run, Run> change) => null;

        public MoveResult Move(
            string id,
            int at,
            StepEvent @event,
            string? detail = null,
            string? startCommit = null,
            Func<Run, Run>? otherChanges = null) => throw new NotSupportedException();

        public IReadOnlyList<StepMove> Moves(string id) => [];

        public bool Remove(string id) => false;
    }
}
