using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Workspaces;

/// <summary>
/// Gives one run an isolated copy of a repository, and takes it away afterwards.
/// </summary>
/// <remarks>
/// Two agents running at the same time must not see each other's edits, which means a working
/// copy each. Downloading the repository again per run would be the obvious way and the wrong
/// one, so this keeps <b>one clone per repository as a cache</b> and cuts a <b>git worktree</b>
/// off it per run — an extra checked-out directory sharing the clone's history. The second run on
/// a repository therefore costs a checkout rather than a download.
/// <para>
/// The risk in that trade is tooling in some target repository that dislikes worktrees, which is
/// real but rare. If it bites, cloning per run instead is a change to this class alone, because
/// nothing above it knows how the directory was made.
/// </para>
/// </remarks>
public interface IWorkspaceProvider
{
    /// <summary>
    /// Cuts a fresh working copy for a card, on a new branch of its own.
    /// </summary>
    /// <exception cref="WorkspaceException">
    /// The request itself is unusable, or another run held the repository's working copies past
    /// the limit.
    /// </exception>
    /// <exception cref="GitCommandException">
    /// Git could not do it — no sign-in, no such repository, no network. Carries a sentence
    /// saying what to do about it.
    /// </exception>
    Task<Workspace> CreateAsync(WorkspaceRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives one back: deletes the directory and git's record of it.
    /// </summary>
    /// <remarks>
    /// Unconditional, and that is the whole policy. <b>A failed run keeps its workspace by not
    /// calling this</b> — a run that failed is a run somebody wants to look inside, and deciding
    /// that belongs to whatever is sequencing the run, not here.
    /// <para>
    /// The branch survives, because commits are evidence even when the run failed. The one
    /// exception is a branch still sitting exactly where it started, which records nothing at all
    /// and is removed with the directory.
    /// </para>
    /// </remarks>
    /// <exception cref="WorkspaceException">
    /// This process does not hold the lock on the data folder the directory is in. Nothing is
    /// deleted.
    /// </exception>
    Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives one back, and optionally deletes its local branch whatever commits it holds.
    /// </summary>
    /// <remarks>
    /// <paramref name="deleteBranch"/> is for a run whose branch's tip GitHub already has, so the
    /// local branch records nothing that is not kept elsewhere. False behaves exactly as
    /// <see cref="ReleaseAsync(Workspace, CancellationToken)"/>.
    /// </remarks>
    Task ReleaseAsync(
        Workspace workspace,
        bool deleteBranch,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Rebuilds the handle to a working copy made earlier, from details written down when it was
    /// made. Runs no git, and neither checks nor creates anything on disk.
    /// </summary>
    /// <remarks>
    /// Handles live in memory, so a restart loses them, while the folders they point at stay on
    /// disk. This is what lets those folders still be given back. It takes plain values rather
    /// than a run on purpose: this code knows nothing about runs, and should not start.
    /// </remarks>
    /// <exception cref="WorkspaceException">
    /// The repository is not a usable name, or the directory is not directly inside this copy's
    /// runs folder.
    /// </exception>
    Workspace Rebuild(
        string repository,
        string directory,
        string branch,
        string baseBranch,
        string baseCommit,
        DateTimeOffset createdAt);

    /// <summary>
    /// Removes the working copies under the workspace root's <c>runs</c> folder that no stored run
    /// owns, and leaves every other folder alone.
    /// </summary>
    /// <remarks>
    /// A folder no run names is one nothing will ever come back for. A failed run's folder is kept,
    /// so somebody can look inside it. Sweeps nothing unless this process holds the lock on the
    /// data folder the working copies are in. Never throws: nothing about the sweep may stop the
    /// tool from starting.
    /// </remarks>
    /// <param name="ownedFolders">The full paths of the folders stored runs name.</param>
    Task SweepAsync(IReadOnlySet<string> ownedFolders, CancellationToken cancellationToken = default);
}

public sealed partial class WorkspaceProvider(
    IGitRunner git,
    IOptions<WorkspaceOptions> options,
    ILogger<WorkspaceProvider> logger,
    TimeSpan? gateWait = null,
    TimeProvider? time = null) : IWorkspaceProvider
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>
    /// One gate per cached clone. Git takes its own locks, but two runs starting together would
    /// otherwise both decide the clone is missing and both try to create it.
    /// </summary>
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The suffix of the sibling a clone is made in and then moved onto the cache path, so a clone
    /// cut off partway leaves nothing under the cache path for the next run to fetch into.
    /// </summary>
    private const string CloningSuffix = ".cloning";

    private WorkspaceOptions Options => options.Value;

    public async Task<Workspace> CreateAsync(
        WorkspaceRequest request,
        CancellationToken cancellationToken = default)
    {
        var (owner, name) = SplitRepository(request.Repository);
        var repository = $"{owner}/{name}";
        var root = Options.ResolveRoot();
        var cache = CachePath(root, owner, name);

        var gate = Gates.GetOrAdd(cache, _ => new SemaphoreSlim(1, 1));
        await EnterGateAsync(gate, cancellationToken);

        try
        {
            await EnsureCloneAsync(repository, cache, cancellationToken);

            // Clears registrations left behind by working copies whose folders were deleted by
            // hand or lost to a crash. Cheap, and it stops old rubbish breaking a new run.
            await git.TryRunAsync(cache, ["worktree", "prune"], cancellationToken: cancellationToken);

            var baseBranch = request.BaseBranch ?? await DefaultBranchAsync(cache, cancellationToken);
            var baseCommit = await ResolveAsync(cache, $"refs/remotes/origin/{baseBranch}", cancellationToken);

            var id = WorkspaceNames.NewId();
            var branch = WorkspaceNames.Branch(request.CardNumber, request.CardTitle, id);
            var directory = Path.Combine(root, "runs", WorkspaceNames.Folder(request.CardNumber, id));

            Directory.CreateDirectory(Path.Combine(root, "runs"));

            // Naming the commit rather than the branch is deliberate: the working copy starts
            // exactly where we recorded, even if someone pushes to the base branch a second later.
            await git.RunAsync(
                cache,
                ["worktree", "add", "-b", branch, directory, baseCommit],
                Options.NetworkTimeout,
                cancellationToken);

            logger.LogInformation(
                "Working copy {Id} for {Repository} is at {Directory} on {Branch}, cut from {BaseBranch} at {BaseCommit}",
                id, repository, directory, branch, baseBranch, baseCommit[..7]);

            return new Workspace
            {
                Id = id,
                Repository = repository,
                Directory = directory,
                Branch = branch,
                BaseBranch = baseBranch,
                BaseCommit = baseCommit,
                CreatedAt = _time.GetUtcNow(),
                CachePath = cache,
            };
        }
        finally
        {
            gate.Release();
        }
    }

    public Task ReleaseAsync(Workspace workspace, CancellationToken cancellationToken = default) =>
        ReleaseAsync(workspace, deleteBranch: false, cancellationToken);

    public async Task ReleaseAsync(
        Workspace workspace,
        bool deleteBranch,
        CancellationToken cancellationToken = default)
    {
        if (!InstanceLock.Covers(workspace.Directory))
        {
            throw new WorkspaceException(
                $"The working copy {workspace.Directory} was not released: this copy does not hold the lock on the data folder it is in.");
        }

        var gate = Gates.GetOrAdd(workspace.CachePath, _ => new SemaphoreSlim(1, 1));
        await EnterGateAsync(gate, cancellationToken);

        try
        {
            var removed = await RemoveWorktreeAsync(workspace.CachePath, workspace.Directory, cancellationToken);

            if (!removed.Succeeded)
            {
                logger.LogWarning(
                    "git would not remove the working copy at {Directory}: {Error}",
                    workspace.Directory, removed.StandardError.Trim());

                DeleteDirectory(workspace.Directory);
            }

            // Whatever happened above, this clears any registration whose folder is now gone. It
            // is what makes "released" mean the same thing in both paths.
            await git.TryRunAsync(
                workspace.CachePath, ["worktree", "prune"], cancellationToken: cancellationToken);

            if (deleteBranch)
            {
                await DeleteBranchAsync(workspace, cancellationToken);
            }
            else
            {
                await DeleteBranchIfUntouchedAsync(workspace, cancellationToken);
            }

            logger.LogInformation("Released working copy {Id} for {Repository}", workspace.Id, workspace.Repository);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task SweepAsync(
        IReadOnlySet<string> ownedFolders,
        CancellationToken cancellationToken = default)
    {
        var runsFolder = Path.Combine(Options.ResolveRoot(), "runs");

        if (!Directory.Exists(runsFolder))
        {
            return;
        }

        // The store that named the owned folders is only this copy's; folders outside the data
        // folder it holds the lock on may be another copy's, owned by runs this store has never
        // seen (#538).
        if (!InstanceLock.Covers(runsFolder))
        {
            logger.LogWarning(
                "The working copies under {Runs} were not swept: this copy does not hold the lock on the data folder they are in",
                runsFolder);

            return;
        }

        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var folder in ownedFolders)
        {
            try
            {
                owned.Add(Normalized(folder));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                logger.LogWarning(ex, "A stored working copy path '{Folder}' could not be understood", folder);
            }
        }

        string[] folders;

        try
        {
            folders = Directory.GetDirectories(runsFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "The working copies under {Runs} could not be looked at", runsFolder);

            return;
        }

        foreach (var folder in folders)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (owned.Contains(Normalized(folder)))
            {
                continue;
            }

            try
            {
                await RemoveUnownedAsync(folder, cancellationToken);
            }
            catch (Exception ex)
            {
                // One folder must never stop the rest, and nothing here may stop the tool starting.
                logger.LogWarning(ex, "The unowned working copy at {Directory} could not be swept", folder);
            }
        }
    }

    /// <summary>
    /// Removes one unowned working copy the way <see cref="ReleaseAsync"/> does, but never deletes a
    /// branch: the folder alone does not say which commits its branch holds.
    /// </summary>
    private async Task RemoveUnownedAsync(string folder, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var cache = CloneOf(folder);

        if (cache is null || !Directory.Exists(Path.Combine(cache, ".git")))
        {
            // An interrupted creation, or a clone since deleted, leaves a folder no worktree
            // registration can be cleared from.
            logger.LogInformation("Removing the unowned working copy {Name}, which no shared clone holds", name);
            DeleteDirectory(folder);

            return;
        }

        // A clone outside the data folder this copy holds is another copy's, named by a folder
        // copied from it, and git is run in none of it (#538).
        if (!InstanceLock.Covers(cache))
        {
            logger.LogInformation(
                "Removing the unowned working copy {Name}, whose clone {Clone} is outside this copy's data folder, so only the folder is deleted",
                name, cache);
            DeleteDirectory(folder);

            return;
        }

        var gate = Gates.GetOrAdd(cache, _ => new SemaphoreSlim(1, 1));
        await EnterGateAsync(gate, cancellationToken);

        try
        {
            var removed = await RemoveWorktreeAsync(cache, folder, cancellationToken);

            if (!removed.Succeeded)
            {
                logger.LogWarning(
                    "git would not remove the unowned working copy {Name} at {Directory}: {Error}",
                    name, folder, removed.StandardError.Trim());

                DeleteDirectory(folder);
            }

            await git.TryRunAsync(cache, ["worktree", "prune"], cancellationToken: cancellationToken);

            if (Directory.Exists(folder))
            {
                logger.LogWarning("The unowned working copy {Name} at {Directory} could not be removed", name, folder);
            }
            else
            {
                logger.LogInformation("Swept away the unowned working copy {Name}", name);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Takes a repository's gate, giving up with a sentence rather than waiting for ever behind a
    /// run that is stuck holding it.
    /// </summary>
    private async Task EnterGateAsync(SemaphoreSlim gate, CancellationToken cancellationToken)
    {
        // A test shortens the wait through the constructor; the sentence names the configured
        // minutes, which is all a person ever runs with.
        var wait = gateWait ?? TimeSpan.FromMinutes(Options.ResolvedGateWaitMinutes);

        if (await gate.WaitAsync(wait, cancellationToken))
        {
            return;
        }

        throw new WorkspaceException(
            "Another run has held this repository's working copies for more than "
            + $"{AsMinutes(Options.ResolvedGateWaitMinutes)}, so this one gave up. Try again.");
    }

    private static string AsMinutes(int count) => count == 1 ? "1 minute" : $"{count} minutes";

    /// <summary>
    /// The shared clone a working copy hangs off, read from the worktree's own <c>.git</c> file, or
    /// null when the folder has no such file and so belongs to no clone.
    /// </summary>
    /// <remarks>
    /// In a worktree <c>.git</c> is a file whose <c>gitdir:</c> line points at
    /// <c>&lt;clone&gt;/.git/worktrees/&lt;name&gt;</c>; the clone is the folder three levels up.
    /// </remarks>
    private static string? CloneOf(string folder)
    {
        var pointer = Path.Combine(folder, ".git");

        if (!File.Exists(pointer))
        {
            return null;
        }

        string? gitdir;

        try
        {
            var line = File.ReadLines(pointer)
                .FirstOrDefault(entry => entry.StartsWith("gitdir:", StringComparison.Ordinal));

            gitdir = line?["gitdir:".Length..].Trim();
        }
        catch (IOException)
        {
            return null;
        }

        if (string.IsNullOrEmpty(gitdir))
        {
            return null;
        }

        if (!Path.IsPathFullyQualified(gitdir))
        {
            gitdir = Path.GetFullPath(Path.Combine(folder, gitdir));
        }

        var worktrees = Path.GetDirectoryName(gitdir);
        var dotGit = worktrees is null ? null : Path.GetDirectoryName(worktrees);

        return dotGit is null ? null : Path.GetDirectoryName(dotGit);
    }

    /// <summary>A full path with any trailing separator trimmed, so two spellings of it compare equal.</summary>
    private static string Normalized(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    public Workspace Rebuild(
        string repository,
        string directory,
        string branch,
        string baseBranch,
        string baseCommit,
        DateTimeOffset createdAt)
    {
        var (owner, name) = SplitRepository(repository);

        // A stored path outside this copy's runs folder came from another data folder's database,
        // and its working copy is that copy's to change and delete (#538).
        if (!Options.IsRunFolder(directory))
        {
            throw new WorkspaceException(
                $"The working copy {directory} is not in this copy's runs folder, {Options.ResolveRunsFolder()}, so it is not this copy's to use.");
        }

        // Folders are named "<card>-<id>", so the id is whatever follows the last dash. Releasing
        // only uses it in a log line, so a folder named some other way costs nothing but that.
        var folder = Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var dash = folder.LastIndexOf('-');

        return new Workspace
        {
            Id = dash < 0 ? folder : folder[(dash + 1)..],
            Repository = $"{owner}/{name}",
            Directory = directory,
            Branch = branch,
            BaseBranch = baseBranch,
            BaseCommit = baseCommit,
            CreatedAt = createdAt,
            CachePath = CachePath(Options.ResolveRoot(), owner, name),
        };
    }

    /// <summary>
    /// Where a repository's shared clone lives. One rule, used both when a working copy is made
    /// and when its handle is rebuilt, so the two can never disagree.
    /// </summary>
    private static string CachePath(string root, string owner, string name) =>
        Path.Combine(root, "repos", owner, name);

    /// <summary>
    /// Makes sure the shared clone exists and is current. Called with the repository's gate held.
    /// </summary>
    private async Task EnsureCloneAsync(string repository, string cache, CancellationToken cancellationToken)
    {
        if (Directory.Exists(Path.Combine(cache, ".git")))
        {
            // Every run refreshes. A run that starts from a stale copy of the base branch produces
            // a pull request with conflicts nobody caused, which is worse than a few seconds here.
            await git.RunAsync(
                cache, ["fetch", "origin", "--prune"], Options.NetworkTimeout, cancellationToken);

            return;
        }

        if (Directory.Exists(cache))
        {
            // A folder with no .git in it is the wreckage of a clone that was interrupted. Left
            // alone it would fail every future run on this repository.
            logger.LogWarning("Removing an incomplete clone of {Repository} at {Cache}", repository, cache);
            DeleteDirectory(cache);
        }

        var staging = cache + CloningSuffix;

        if (Directory.Exists(staging))
        {
            // A clone cut off partway leaves this sibling behind, and git will not clone into a
            // folder that is not empty, so left alone every later attempt to clone this repository
            // would fail.
            logger.LogWarning("Removing an incomplete clone of {Repository} at {Staging}", repository, staging);
            DeleteDirectory(staging);
        }

        var parent = Path.GetDirectoryName(cache)
            ?? throw new WorkspaceException($"'{cache}' has no parent folder to clone into.");

        Directory.CreateDirectory(parent);

        logger.LogInformation(
            "Cloning {Repository} into the workspace cache. This happens once per repository.", repository);

        // --no-checkout because nothing ever works in this copy; it exists to hold history that
        // the per-run working copies share. Checking out files here would double the disk cost to
        // no purpose.
        await git.RunAsync(
            parent,
            ["clone", "--no-checkout", CloneUrl(repository), staging],
            Options.NetworkTimeout,
            cancellationToken);

        // Moved into place only once git has exited successfully, so the cache path is never a
        // half-made clone.
        Directory.Move(staging, cache);
    }

    /// <summary>
    /// Which branch the repository treats as its default.
    /// </summary>
    /// <remarks>
    /// Git records this locally as a pointer set when a repository is first cloned — but not every
    /// clone has one, including clones that pre-date someone renaming the default branch. When it
    /// is missing the remote is asked and the answer written down, so the network cost is paid
    /// once rather than per run.
    /// </remarks>
    private async Task<string> DefaultBranchAsync(string cache, CancellationToken cancellationToken)
    {
        var head = await git.TryRunAsync(
            cache, ["symbolic-ref", "--short", "refs/remotes/origin/HEAD"], cancellationToken: cancellationToken);

        if (!head.Succeeded)
        {
            await git.RunAsync(
                cache, ["remote", "set-head", "origin", "--auto"], Options.NetworkTimeout, cancellationToken);

            head = await git.RunAsync(
                cache, ["symbolic-ref", "--short", "refs/remotes/origin/HEAD"], cancellationToken: cancellationToken);
        }

        // Comes back as "origin/main"; the part after the remote name is the branch.
        var pointer = head.StandardOutput.Trim();
        var slash = pointer.IndexOf('/');

        if (slash < 0 || slash == pointer.Length - 1)
        {
            throw new WorkspaceException(
                $"Could not work out which branch this repository treats as its default: " +
                $"git answered '{pointer}'.");
        }

        return pointer[(slash + 1)..];
    }

    private async Task<string> ResolveAsync(string cache, string reference, CancellationToken cancellationToken)
    {
        var found = await git.TryRunAsync(
            cache, ["rev-parse", "--verify", reference], cancellationToken: cancellationToken);

        if (!found.Succeeded)
        {
            throw new WorkspaceException(
                $"The repository has no branch called '{reference.Split('/')[^1]}' to start from.");
        }

        return found.StandardOutput.Trim();
    }

    /// <summary>
    /// Removes the run's branch when it still points exactly where it started.
    /// </summary>
    /// <remarks>
    /// A branch identical to its base records nothing — the run finished without committing, or
    /// never got that far. Anything with a commit on it stays, including a failed run's, because
    /// a failure you can read is worth more than a tidy branch list.
    /// </remarks>
    private async Task DeleteBranchIfUntouchedAsync(Workspace workspace, CancellationToken cancellationToken)
    {
        var tip = await git.TryRunAsync(
            workspace.CachePath,
            ["rev-parse", "--verify", $"refs/heads/{workspace.Branch}"],
            cancellationToken: cancellationToken);

        if (!tip.Succeeded
            || !string.Equals(tip.StandardOutput.Trim(), workspace.BaseCommit, StringComparison.Ordinal))
        {
            return;
        }

        var deleted = await git.TryRunAsync(
            workspace.CachePath,
            ["branch", "-D", workspace.Branch],
            cancellationToken: cancellationToken);

        if (!deleted.Succeeded)
        {
            logger.LogDebug(
                "Left the empty branch {Branch} in place: {Error}",
                workspace.Branch, deleted.StandardError.Trim());
        }
    }

    /// <summary>
    /// Removes the run's branch whatever commits it holds. A branch already gone is not an error.
    /// </summary>
    private async Task DeleteBranchAsync(Workspace workspace, CancellationToken cancellationToken)
    {
        var deleted = await git.TryRunAsync(
            workspace.CachePath,
            ["branch", "-D", workspace.Branch],
            cancellationToken: cancellationToken);

        if (!deleted.Succeeded)
        {
            logger.LogDebug(
                "Left the branch {Branch} in place: {Error}",
                workspace.Branch, deleted.StandardError.Trim());
        }
    }

    /// <summary>
    /// Removes a working copy and git's record of it. Called with the shared clone's gate held.
    /// </summary>
    private async Task<ProcessResult> RemoveWorktreeAsync(
        string cache,
        string folder,
        CancellationToken cancellationToken)
    {
        // git refuses to remove a locked working copy, and prune never clears a locked one's record,
        // which would leave its branch checked out in a folder that no longer exists. Unlocking one
        // that is not locked fails, harmlessly.
        await git.TryRunAsync(cache, ["worktree", "unlock", folder], cancellationToken: cancellationToken);

        // --force because an agent will have left changes behind, and git refuses to remove a
        // working copy with uncommitted work in it. Refusing here would strand the directory
        // forever, which is the one outcome releasing exists to prevent.
        return await git.TryRunAsync(
            cache,
            ["worktree", "remove", "--force", folder],
            Options.NetworkTimeout,
            cancellationToken);
    }

    /// <summary>
    /// Deletes a folder, including the read-only files git leaves in its object store on Windows.
    /// </summary>
    private void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(path, recursive: true);
        }
        catch (Exception ex)
        {
            // Usually something still holding a file open. Worth knowing about, never worth
            // failing a run over.
            logger.LogWarning(ex, "Could not delete {Directory}", path);
        }
    }

    /// <summary>
    /// Splits <c>owner/name</c> and refuses anything else.
    /// </summary>
    /// <remarks>
    /// This is validation with teeth, not politeness: both halves become folder names, so a value
    /// containing <c>..</c> or a second slash would write outside the workspace root. The pattern
    /// requires each half to start with a letter or digit, which is what rules that out.
    /// </remarks>
    private static (string Owner, string Name) SplitRepository(string repository)
    {
        var trimmed = repository?.Trim() ?? "";

        if (!RepositoryName().IsMatch(trimmed))
        {
            throw new WorkspaceException(
                $"'{repository}' is not a repository name. It should be owner and name separated " +
                $"by a slash, for example 'alwaysmiddle/KnowledgeNetwork-Code'.");
        }

        var parts = trimmed.Split('/');

        return (parts[0], parts[1]);
    }

    /// <remarks>
    /// No sign-in is embedded here. Git uses whatever the machine already has saved, which is why
    /// no secret lives in this codebase. A private repository the signed-in account cannot see
    /// fails with a message saying exactly that.
    /// </remarks>
    private static string CloneUrl(string repository) => $"https://github.com/{repository}.git";

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*/[A-Za-z0-9][A-Za-z0-9._-]*$")]
    private static partial Regex RepositoryName();
}
