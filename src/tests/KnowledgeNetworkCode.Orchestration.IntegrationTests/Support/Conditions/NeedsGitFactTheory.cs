using System.Runtime.CompilerServices;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Conditions;

/// <summary>A theory that needs git, skipped rather than failed when git is not installed.</summary>
/// <remarks>
/// <see cref="NeedsGitFact"/> derives from <see cref="FactAttribute"/>, so it cannot sit on a
/// theory: xUnit finds a theory by its own attribute. This one is both, so a theory that writes
/// real commits is skipped on a machine without git in the same way a fact is.
/// </remarks>
internal sealed class NeedsGitFactTheory : TheoryAttribute
{
    public NeedsGitFactTheory([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!Toolchain.HasGit)
        {
            Skip = "git is not on PATH, and these tests write real commits.";
        }
    }
}
