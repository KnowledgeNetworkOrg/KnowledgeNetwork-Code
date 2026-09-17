using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Rebuilding a working-copy handle from what a run stored, which is what lets a discard after a
/// restart still give the folder back.
/// </summary>
/// <remarks>
/// Rebuilding runs no git, so nothing here clones or touches a network. The workspace root is a
/// temporary folder named in the options, never the machine's own
/// <c>%LocalAppData%\KnowledgeNetwork-Code</c>, which holds the working copy of whatever tool
/// launched these tests.
/// </remarks>
public sealed class WorkspaceProviderTests
{
    [Fact]
    public void A_rebuilt_handle_finds_the_shared_clone_where_creating_one_put_it()
    {
        var root = Path.Combine(Path.GetTempPath(), "kn-workspaces-not-created");
        var directory = Path.Combine(root, "runs", "31-a3f21b9c");
        var startedAt = DateTimeOffset.UtcNow;

        var workspace = NewProvider(root).Rebuild(
            "someone/some-repo",
            directory,
            "run/31-the-agent-steps-a3f21b9c",
            "main",
            "9f3b0cbdeadbeef0000000000000000000000000",
            startedAt);

        Assert.Equal(Path.Combine(root, "repos", "someone", "some-repo"), workspace.CachePath);
        Assert.Equal("a3f21b9c", workspace.Id);
        Assert.Equal("someone/some-repo", workspace.Repository);
        Assert.Equal(directory, workspace.Directory);
        Assert.Equal("run/31-the-agent-steps-a3f21b9c", workspace.Branch);
        Assert.Equal("main", workspace.BaseBranch);
        Assert.Equal("9f3b0cbdeadbeef0000000000000000000000000", workspace.BaseCommit);
        Assert.Equal(startedAt, workspace.CreatedAt);

        // Rebuilding is bookkeeping only; it must never make folders appear.
        Assert.False(Directory.Exists(root));
    }

    [Theory]
    [InlineData("not-a-repository")]
    [InlineData("someone/../escape")]
    [InlineData("../someone/some-repo")]
    [InlineData("someone/some-repo/extra")]
    public void A_rebuilt_handle_refuses_a_repository_name_creating_one_would_refuse(string repository)
    {
        var provider = NewProvider(Path.Combine(Path.GetTempPath(), "kn-workspaces-not-created"));

        Assert.Throws<WorkspaceException>(() => provider.Rebuild(
            repository,
            Path.Combine(Path.GetTempPath(), "31-a3f21b9c"),
            "run/31-a3f21b9c",
            "main",
            "9f3b0cbdeadbeef0000000000000000000000000",
            DateTimeOffset.UtcNow));
    }

    private static WorkspaceProvider NewProvider(string root) =>
        new(
            new GitRunner(new ProcessRunner(), NullLogger<GitRunner>.Instance),
            Options.Create(new WorkspaceOptions { Root = root }),
            NullLogger<WorkspaceProvider>.Instance);
}
