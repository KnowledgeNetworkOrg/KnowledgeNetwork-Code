using KnowledgeNetwork.Orchestration.Runs.Storage;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Fakes;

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
}
