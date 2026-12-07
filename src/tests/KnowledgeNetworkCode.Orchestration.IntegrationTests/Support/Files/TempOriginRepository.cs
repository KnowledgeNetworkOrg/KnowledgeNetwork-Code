using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Files;

/// <summary>
/// A bare repository standing in for GitHub, with a working copy arranged exactly as a run's is.
/// </summary>
/// <remarks>
/// Real git on both ends, deliberately. Pushing is the one part of landing that cannot be checked
/// by reading the code: what matters is that the branch actually arrives somewhere else, and only
/// a real remote can answer that. A bare repository on disk is a remote in every sense git cares
/// about, and needs no network and no sign-in.
/// <para>
/// The working copy is a <b>worktree</b> hanging off a shared clone rather than a clone of its
/// own, because that is what a run is really given. A worktree keeps its remotes in the clone
/// rather than in itself, so "can this directory push?" is a genuinely different question there,
/// and it is the question that matters.
/// </para>
/// <para>
/// That question is still proved by
/// <c>AgentStepRunnerRunAsyncReviewTests.RunAsync_ReviewChangesALockedFile_HoldsItInTheCommitApartAndPushes</c>,
/// <c>AgentStepRunnerRunAsyncReviewTests.CommitRoundApartAsync_FilesLeftByTheRound_CommitsAndPushesThemApartOnce</c>
/// and <c>AgentStepRunnerRunAsyncCheckTests.RunAsync_CheckChangesTheLockedList_CommitsItApartAndHoldsIt</c>;
/// a card that moves any of them must keep one here.
/// </para>
/// </remarks>
internal sealed class TempOriginRepository : IDisposable
{
    private readonly TempFolder _folder;

    private TempOriginRepository(string origin, string directory, IGitRunner git, TempFolder folder)
    {
        Origin = origin;
        Directory = directory;
        Git = git;
        _folder = folder;
    }

    /// <summary>The bare repository the working copy pushes to.</summary>
    public string Origin { get; }

    /// <summary>The working copy a run would have been given.</summary>
    public string Directory { get; }

    public IGitRunner Git { get; }

    public IStepCommits Commits =>
        new StepCommits(Git, Options.Create(new WorkspaceOptions()), NullLogger<StepCommits>.Instance);

    /// <summary>The commit the run's branch was cut from.</summary>
    public string BaseCommit { get; private set; } = "";

    public string Branch { get; private set; } = "";

    public static async Task<TempOriginRepository> NewAsync(string branch)
    {
        var folder = new TempFolder("kn-landing-");
        var root = folder.Path;
        var origin = Path.Combine(root, "origin.git");
        var seed = Path.Combine(root, "seed");
        var cache = Path.Combine(root, "cache");
        var directory = Path.Combine(root, "work");
        var git = RealGitRunnerBuilder.Build();

        System.IO.Directory.CreateDirectory(origin);

        await git.RunAsync(origin, ["init", "--bare", "--initial-branch=main"]);

        // Something has to put a first commit at the far end before anything can be cut from it.
        await git.RunAsync(root, ["clone", origin, seed]);
        await Configure(git, seed);

        await File.WriteAllTextAsync(Path.Combine(seed, "README.md"), "start" + Environment.NewLine);

        await git.RunAsync(seed, ["add", "--all"]);
        await git.RunAsync(seed, ["commit", "--message", "First commit"]);
        await git.RunAsync(seed, ["push", "origin", "main"]);

        // From here this is the shape a run is really handed: one shared clone per repository with
        // nothing checked out in it, and one extra checked-out directory cut off it per run.
        await git.RunAsync(root, ["clone", "--no-checkout", origin, cache]);
        await Configure(git, cache);

        var head = await git.RunAsync(cache, ["rev-parse", "--verify", "refs/remotes/origin/main"]);
        var baseCommit = head.StandardOutput.Trim();

        await git.RunAsync(cache, ["worktree", "add", "-b", branch, directory, baseCommit]);

        return new TempOriginRepository(origin, directory, git, folder)
        {
            BaseCommit = baseCommit,
            Branch = branch,
        };
    }

    /// <summary>
    /// Names the author locally, so the test does not depend on how this machine is configured and
    /// does not write that machine's identity into anything.
    /// </summary>
    private static async Task Configure(IGitRunner git, string directory)
    {
        await git.RunAsync(directory, ["config", "user.name", "Landing Test"]);
        await git.RunAsync(directory, ["config", "user.email", "tests@example.invalid"]);
    }

    /// <summary>Writes a file into the working copy, creating its folder if it is not there yet.</summary>
    public async Task WriteAsync(string relativePath, string contents)
    {
        var full = Path.Combine(Directory, relativePath);

        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(full)!);

        await File.WriteAllTextAsync(full, contents);
    }

    /// <summary>Commits a change the way a step would, message and all, and says what it is called.</summary>
    public async Task<string> CommitAsync(string message, string? file = null, string contents = "")
    {
        if (file is not null)
        {
            var full = Path.Combine(Directory, file);

            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(full)!);

            await File.WriteAllTextAsync(full, contents);
            await Git.RunAsync(Directory, ["add", "--all"]);
        }

        await Git.RunAsync(
            Directory, ["commit", "--allow-empty", "--cleanup=whitespace", "--message", message]);

        var head = await Git.RunAsync(Directory, ["rev-parse", "HEAD"]);

        return head.StandardOutput.Trim();
    }

    public async Task<int> CommitCountAsync()
    {
        var result = await Git.RunAsync(Directory, ["rev-list", "--count", "HEAD"]);

        return int.Parse(result.StandardOutput.Trim());
    }

    public async Task<string> MessageOfHeadAsync()
    {
        var result = await Git.RunAsync(Directory, ["log", "-1", "--format=%B"]);

        return result.StandardOutput;
    }

    /// <summary>The paths one commit touched, which is how "and nothing else" is checked.</summary>
    public async Task<string> FilesInHeadAsync()
    {
        var result = await Git.RunAsync(Directory, ["show", "--name-only", "--format=", "HEAD"]);

        return result.StandardOutput.Trim();
    }

    /// <summary>Whether the branch has arrived at the far end.</summary>
    public async Task<bool> OriginHasBranchAsync(string branch)
    {
        var found = await Git.TryRunAsync(Origin, ["rev-parse", "--verify", $"refs/heads/{branch}"]);

        return found.Succeeded;
    }

    /// <summary>
    /// Adds a commit to the base branch at the far end, as somebody else's change on the branch a
    /// run merges into would, and leaves the working copy's remote-tracking ref untouched.
    /// </summary>
    /// <param name="executable">Whether the commit also sets the file's executable bit.</param>
    public async Task AdvanceBaseAsync(string file, string contents, bool executable = false)
    {
        using var clone = new TempFolder("kn-base-");

        await Git.RunAsync(clone.Path, ["clone", Origin, "."]);
        await Git.RunAsync(clone.Path, ["config", "user.name", "Base Branch"]);
        await Git.RunAsync(clone.Path, ["config", "user.email", "tests@example.invalid"]);

        var full = Path.Combine(clone.Path, file);

        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, contents);

        await Git.RunAsync(clone.Path, ["add", "--all"]);

        if (executable)
        {
            await Git.RunAsync(clone.Path, ["update-index", "--chmod=+x", file]);
        }

        await Git.RunAsync(clone.Path, ["commit", "--message", "The base branch moved"]);
        await Git.RunAsync(clone.Path, ["push", "origin", "HEAD:main"]);
    }

    public void Dispose() => _folder.Dispose();
}
