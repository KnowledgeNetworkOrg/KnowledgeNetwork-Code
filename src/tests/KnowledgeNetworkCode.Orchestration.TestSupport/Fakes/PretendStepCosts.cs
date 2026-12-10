using KnowledgeNetworkCode.Orchestration.Runs.Storage;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>Keeps every cost it is given, or throws, standing in for a store that cannot be written.</summary>
internal sealed class PretendStepCosts : IStepCosts
{
    public List<StepCost> Recorded { get; } = [];

    public bool Throws { get; init; }

    public void Record(StepCost cost)
    {
        if (Throws)
        {
            throw new InvalidOperationException("the cost store could not be written");
        }

        Recorded.Add(cost);
    }

    public RunSpend SpentBy(string runId) =>
        RunSpend.Of(Recorded.Where(cost => string.Equals(cost.RunId, runId, StringComparison.OrdinalIgnoreCase)));
}
