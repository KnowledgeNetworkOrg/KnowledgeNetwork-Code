using System.Runtime.CompilerServices;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>
/// A test that launches the real Claude Code CLI. Skipped unless it is asked for, because it
/// spends allowance.
/// </summary>
internal sealed class NeedsClaudeCliFact : FactAttribute
{
    public NeedsClaudeCliFact([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!Toolchain.AgentTestsRequested)
        {
            Skip = "Set KN_RUN_AGENT_TESTS=1 to run this: it launches a real agent and spends allowance.";
        }
        else if (!Toolchain.HasClaudeCli)
        {
            Skip = "The claude CLI is not on PATH.";
        }
    }
}
