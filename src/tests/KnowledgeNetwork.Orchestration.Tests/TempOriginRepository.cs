using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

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
/// </remarks>
internal sealed class TempOriginRepository : IDisposable
{
    private TempOriginRepository(string root, string origin, string directory, IGitRunner git)
    {
        Root = root;
        Origin = origin;
        Directory = directory;
        Git = git;
    }

    private string Root { get; }

    /// <summary>The bare repository the working copy pushes to.</summary>
    public string Origin { get; }

    /// <summary>The working copy a run would have been given.</summary>
    public string Directory { get; }

    public IGitRunner Git { get; }

    public IStepCommits Commits => new StepCommits(Git, NullLogger<StepCommits>.Instance);

    /// <summary>The commit the run's branch was cut from.</summary>
    public string BaseCommit { get; private set; } = "";

    public string Branch { get; private set; } = "";

    public static async Task<TempOriginRepository> NewAsync(string branch)
    {
        var root = System.IO.Directory.CreateTempSubdirectory("kn-landing-").FullName;
        var origin = Path.Combine(root, "origin.git");
        var seed = Path.Combine(root, "seed");
        var cache = Path.Combine(root, "cache");
        var directory = Path.Combine(root, "work");
        var git = new GitRunner(new ProcessRunner(), NullLogger<GitRunner>.Instance);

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

        return new TempOriginRepository(root, origin, directory, git)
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
    public async Task AdvanceBaseAsync(string file, string contents)
    {
        var clone = System.IO.Directory.CreateTempSubdirectory("kn-base-").FullName;

        try
        {
            await Git.RunAsync(clone, ["clone", Origin, "."]);
            await Git.RunAsync(clone, ["config", "user.name", "Base Branch"]);
            await Git.RunAsync(clone, ["config", "user.email", "tests@example.invalid"]);

            var full = Path.Combine(clone, file);

            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllTextAsync(full, contents);

            await Git.RunAsync(clone, ["add", "--all"]);
            await Git.RunAsync(clone, ["commit", "--message", "The base branch moved"]);
            await Git.RunAsync(clone, ["push", "origin", "HEAD:main"]);
        }
        finally
        {
            try
            {
                // Git marks objects and refs read-only, and Windows refuses to delete those until
                // the flag is cleared: the same reason Dispose clears them.
                foreach (var path in System.IO.Directory.EnumerateFiles(
                    clone, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                }

                System.IO.Directory.Delete(clone, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or DirectoryNotFoundException)
            {
            }
        }
    }

    public void Dispose()
    {
        try
        {
            // Git marks objects read-only and Windows refuses to delete those until the flag is
            // cleared. A leftover temporary folder is not worth failing a passing test over.
            foreach (var file in System.IO.Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            System.IO.Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
        }
    }
}
