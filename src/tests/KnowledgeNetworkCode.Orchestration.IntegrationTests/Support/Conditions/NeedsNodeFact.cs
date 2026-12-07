using System.Runtime.CompilerServices;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>A test that needs Node, skipped rather than failed when Node is not installed.</summary>
internal sealed class NeedsNodeFact : FactAttribute
{
    public NeedsNodeFact([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!Toolchain.HasNode)
        {
            Skip = "Node is not on PATH, and these tests need a program that writes on a timer.";
        }
    }
}
