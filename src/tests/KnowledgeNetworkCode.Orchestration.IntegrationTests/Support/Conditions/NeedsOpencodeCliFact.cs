using System.Runtime.CompilerServices;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>
/// A test that launches the real opencode CLI. Skipped unless it is asked for, because it spends
/// allowance.
/// </summary>
internal sealed class NeedsOpencodeCliFact : FactAttribute
{
    public NeedsOpencodeCliFact([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!Toolchain.AgentTestsRequested)
        {
            Skip = "Set KN_RUN_AGENT_TESTS=1 to run this: it launches a real agent and spends allowance.";
        }
        else if (!Toolchain.HasOpencodeCli)
        {
            Skip = "The opencode CLI is not on PATH.";
        }
    }
}
