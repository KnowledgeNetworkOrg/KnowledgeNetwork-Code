using KnowledgeNetworkCode.Orchestration.Git;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Git;

/// <summary>
/// A path as git writes it, turned into a path on this computer.
/// </summary>
public sealed class GitPathsTests
{
    [Fact]
    public void OnDisk_SlashedPath_JoinsEachFolder()
    {
        // Written against Path.Combine rather than a literal, so the same expectation holds whether
        // the computer separates folders with / or \.
        var directory = Path.Combine("root", "copy");

        GitPaths.OnDisk(directory, "a/b/c.md")
            .ShouldBe(Path.Combine(directory, "a", "b", "c.md"));
    }

    [Fact]
    public void OnDisk_PathWithNoSlash_JoinsItUnchanged()
    {
        var directory = Path.Combine("root", "copy");

        GitPaths.OnDisk(directory, "a.md").ShouldBe(Path.Combine(directory, "a.md"));
    }
}
