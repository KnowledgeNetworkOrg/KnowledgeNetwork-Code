namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>A test that needs Node, skipped rather than failed when Node is not installed.</summary>
internal sealed class NeedsNodeFact : FactAttribute
{
    public NeedsNodeFact()
    {
        if (!Toolchain.HasNode)
        {
            Skip = "Node is not on PATH, and these tests need a program that writes on a timer.";
        }
    }
}
