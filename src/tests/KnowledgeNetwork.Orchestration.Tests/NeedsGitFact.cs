namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>A test that needs git, skipped rather than failed when git is not installed.</summary>
internal sealed class NeedsGitFact : FactAttribute
{
    public NeedsGitFact()
    {
        if (!Toolchain.HasGit)
        {
            Skip = "git is not on PATH, and these tests write real commits.";
        }
    }
}
