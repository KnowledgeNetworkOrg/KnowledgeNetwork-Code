using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Files;

/// <summary>
/// A throwaway git repository with one commit in it.
/// </summary>
/// <remarks>
/// Real git rather than a stand-in, deliberately. What is being tested is that git parses the
/// trailers this code writes, and only git can answer that.
/// <para>
/// It sets its own name and email locally, so the test does not depend on how the machine running
/// it happens to be configured, and does not write that machine's identity into anything.
/// </para>
/// <para>
/// For the same reason it turns off line-ending conversion. Git for Windows sets
/// <c>core.autocrlf=true</c> for the whole machine, so a file git writes back (a checkout, a
/// restore) would come out with <c>\r\n</c> and fail a test that wrote <c>\n</c>.
/// </para>
/// </remarks>
internal sealed class TempRepository : ITestRepository, IDisposable
{
    private readonly TempFolder _folder;

    private TempRepository(string path, IGitRunner git, TempFolder folder)
    {
        Path = path;
        Git = git;
        _folder = folder;
    }

    public string Path { get; }

    public IGitRunner Git { get; }

    public IStepCommits Commits =>
        new StepCommits(Git, Options.Create(new WorkspaceOptions()), NullLogger<StepCommits>.Instance);

    public static async Task<TempRepository> NewAsync() =>
        await PrepareAsync(new TempFolder("kn-repo-"));

    /// <summary>Builds the start every real test needs in a folder the caller already made.</summary>
    internal static Task<TempRepository> PrepareAsync(TempFolder folder) =>
        PrepareAsync(folder, RealGitRunnerBuilder.Build());

    /// <summary>Builds the start with the runner the caller gives it, so a fixture's build can run uncounted.</summary>
    internal static async Task<TempRepository> PrepareAsync(TempFolder folder, IGitRunner git)
    {
        var directory = folder.Path;

        await git.RunAsync(directory, ["init", "--initial-branch=main"]);
        await git.RunAsync(directory, ["config", "user.name", "Step Commit Test"]);
        await git.RunAsync(directory, ["config", "user.email", "tests@example.invalid"]);
        await git.RunAsync(directory, ["config", "core.autocrlf", "false"]);

        await File.WriteAllTextAsync(System.IO.Path.Combine(directory, "README.md"), "start\n");

        await git.RunAsync(directory, ["add", "--all"]);
        await git.RunAsync(directory, ["commit", "--message", "First commit"]);

        return new TempRepository(directory, git, folder);
    }

    /// <summary>Wraps a folder the fixture already made into a repository.</summary>
    internal static TempRepository Wrap(TempFolder folder) =>
        Wrap(folder, RealGitRunnerBuilder.Build());

    /// <summary>Wraps it with the runner the caller gives it, so a fixture's build can run uncounted.</summary>
    internal static TempRepository Wrap(TempFolder folder, IGitRunner git) =>
        new(folder.Path, git, folder);

    public async Task WriteAsync(string relativePath, string contents)
    {
        var full = System.IO.Path.Combine(Path, relativePath);

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);

        await File.WriteAllTextAsync(full, contents);
    }

    /// <summary>What git itself makes of the trailers on the most recent commit.</summary>
    public async Task<IReadOnlyDictionary<string, string>> TrailersOfHeadAsync()
    {
        var result = await Git.RunAsync(
            Path,
            ["log", "-1", "--format=%(trailers:only=true,unfold=true)"]);

        return result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(':', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim());
    }

    /// <summary>
    /// The trailer keys on the most recent commit, in the order git writes them, with a repeated
    /// key kept once for each time it appears.
    /// </summary>
    /// <remarks>
    /// <see cref="TrailersOfHeadAsync"/> answers a dictionary, which loses the order and cannot
    /// hold two <c>Held</c> trailers. This reads the same block and keeps both.
    /// </remarks>
    public async Task<IReadOnlyList<string>> TrailerKeysOfHeadAsync()
    {
        var result = await Git.RunAsync(
            Path,
            ["log", "-1", "--format=%(trailers:only=true,unfold=true)"]);

        return result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(':', 2))
            .Where(parts => parts.Length == 2)
            .Select(parts => parts[0].Trim())
            .ToList();
    }

    public async Task<string> MessageOfHeadAsync()
    {
        var result = await Git.RunAsync(Path, ["log", "-1", "--format=%B"]);

        return result.StandardOutput;
    }

    public async Task<int> CommitCountAsync()
    {
        var result = await Git.RunAsync(Path, ["rev-list", "--count", "HEAD"]);

        return int.Parse(result.StandardOutput.Trim());
    }

    public void Dispose() => _folder.Dispose();
}
