using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Settings;
using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Settings;

/// <summary>
/// The exclude line that keeps a checkout's personal settings file out of git, written through real
/// git so that a worktree's <c>.git</c> file is covered too.
/// </summary>
public sealed class PersonalFileExclusionTests
{
    [NeedsGitFact]
    public async Task EnsureAsync_ACheckout_AddsTheLineOnce()
    {
        using var repo = await TempRepository.NewAsync();
        var exclusion = new PersonalFileExclusion(
            repo.Git,
            NullLogger<PersonalFileExclusion>.Instance);

        await exclusion.EnsureAsync(repo.Path);
        await exclusion.EnsureAsync(repo.Path);

        var lines = (await File.ReadAllLinesAsync(ExcludeFile(repo.Path)))
            .Count(line => line.Trim() == PersonalFileExclusion.Line);

        lines.ShouldBe(1);
    }

    [NeedsGitFact]
    public async Task EnsureAsync_AWorktree_AddsTheLineToTheWorktreesOwnExclude()
    {
        using var repo = await TempRepository.NewAsync();
        using var folder = new TempFolder();
        var worktree = Path.Combine(folder.Path, "worktree");

        await repo.Git.RunAsync(repo.Path, ["worktree", "add", "-b", "other", worktree]);
        await new PersonalFileExclusion(repo.Git, NullLogger<PersonalFileExclusion>.Instance)
            .EnsureAsync(worktree);

        var answer = await repo.Git.RunAsync(worktree, ["rev-parse", "--git-path", "info/exclude"]);
        var reported = answer.StandardOutput.Trim();
        var file = Path.IsPathRooted(reported) ? reported : Path.Combine(worktree, reported);

        File.ReadAllText(file).ShouldContain(PersonalFileExclusion.Line);
    }

    [NeedsGitFact]
    public async Task EnsureAsync_AlreadyPresent_ChangesNothing()
    {
        using var repo = await TempRepository.NewAsync();
        var exclude = ExcludeFile(repo.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(exclude)!);
        await File.WriteAllTextAsync(exclude, "# keep me\n" + PersonalFileExclusion.Line + "\n");

        await new PersonalFileExclusion(repo.Git, NullLogger<PersonalFileExclusion>.Instance)
            .EnsureAsync(repo.Path);

        (await File.ReadAllTextAsync(exclude)).ShouldBe("# keep me\n" + PersonalFileExclusion.Line + "\n");
    }

    [NeedsGitFact]
    public async Task EnsureAsync_TheToolsOwnClone_AddsTheLine()
    {
        using var repo = await TempRepository.NewAsync();
        using var folder = new TempFolder();
        var start = Path.Combine(repo.Path, "bin", "Debug");
        Directory.CreateDirectory(start);

        var projects = new ListedProjects(
            new FixedOptions<ComputerOptions>(new ComputerOptions()),
            new FixedOptions<HomeRepositoryOptions>(new HomeRepositoryOptions()),
            UserFolder.Resolve(Path.Combine(folder.Path, "user")),
            repo.Git,
            SharedFileCopiesBuilder.Refusing(folder),
            start);

        projects.UsesToolClone.ShouldBeTrue();

        foreach (var project in projects.All)
        {
            await new PersonalFileExclusion(repo.Git, NullLogger<PersonalFileExclusion>.Instance)
                .EnsureAsync(project.Path);
        }

        (await File.ReadAllTextAsync(ExcludeFile(repo.Path))).ShouldContain(PersonalFileExclusion.Line);
    }

    [NeedsGitFact]
    public async Task EnsureAsync_ExcludeFileCannotBeWritten_LogsAndDoesNotThrow()
    {
        using var repo = await TempRepository.NewAsync();
        var exclude = ExcludeFile(repo.Path);

        if (File.Exists(exclude))
        {
            File.Delete(exclude);
        }

        Directory.CreateDirectory(exclude);

        var logger = new RecordingLogger<PersonalFileExclusion>();

        await new PersonalFileExclusion(repo.Git, logger).EnsureAsync(repo.Path);

        logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Warning);
    }

    [NeedsGitFact]
    public async Task EnsureAsync_NotACheckout_LogsAndDoesNotThrow()
    {
        using var folder = new TempFolder();
        var logger = new RecordingLogger<PersonalFileExclusion>();
        var exclusion = new PersonalFileExclusion(
            new GitRunner(new ProcessRunner(), NullLogger<GitRunner>.Instance),
            logger);

        await exclusion.EnsureAsync(folder.Path);

        logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Warning);
    }

    private static string ExcludeFile(string checkout) =>
        Path.Combine(checkout, ".git", "info", "exclude");
}
