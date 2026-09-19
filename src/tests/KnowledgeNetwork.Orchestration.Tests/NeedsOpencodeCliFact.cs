namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// A test that launches the real opencode CLI. Skipped unless it is asked for, because it spends
/// allowance.
/// </summary>
internal sealed class NeedsOpencodeCliFact : FactAttribute
{
    public NeedsOpencodeCliFact()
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
