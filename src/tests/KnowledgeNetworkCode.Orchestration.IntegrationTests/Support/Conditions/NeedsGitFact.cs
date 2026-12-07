using System.Runtime.CompilerServices;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>A test that needs git, skipped rather than failed when git is not installed.</summary>
internal sealed class NeedsGitFact : FactAttribute
{
    public NeedsGitFact([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!Toolchain.HasGit)
        {
            Skip = "git is not on PATH, and these tests write real commits.";
        }
    }
}
