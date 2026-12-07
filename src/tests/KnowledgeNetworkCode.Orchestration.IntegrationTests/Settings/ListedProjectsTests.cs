using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Settings;

/// <summary>A project's GitHub repository read from a real git checkout's origin remote.</summary>
public sealed class ListedProjectsTests
{
    [NeedsGitFact]
    public async Task RepositoryAsync_HttpsOrigin_GivesOwnerAndName()
    {
        // Both origin forms are read by one rule, proved in the unit tests; this is the real git
        // remote that reaches it.
        using var repo = await TempRepository.NewAsync();
        await repo.Git.RunAsync(
            repo.Path,
            ["remote", "add", "origin", "https://github.com/owner/name.git"]);

        var (projects, project) = Projects(repo);

        var repository = await projects.RepositoryAsync(project);

        repository.Repository.ShouldBe("owner/name");
        repository.Problem.ShouldBeNull();
    }

    [NeedsGitFact]
    public async Task RepositoryAsync_NoOrigin_GivesNullAndTheSentence()
    {
        using var repo = await TempRepository.NewAsync();
        var (projects, project) = Projects(repo);

        var repository = await projects.RepositoryAsync(project);

        repository.Repository.ShouldBeNull();
        repository.Problem.ShouldBe(
            $"{repo.Path} has no GitHub remote named origin, so its profiles cannot be read.");
    }

    private static (ListedProjects Projects, ListedProject Project) Projects(TempRepository repo)
    {
        using var folder = new TempFolder();
        var user = UserFolder.Resolve(Path.Combine(folder.Path, "user"));
        Directory.CreateDirectory(user.Path);

        var projects = new ListedProjects(
            new FixedOptions<ComputerOptions>(
                new ComputerOptions { HomeRepositories = [repo.Path] }),
            new FixedOptions<HomeRepositoryOptions>(new HomeRepositoryOptions()),
            user,
            repo.Git,
            SharedFileCopiesBuilder.Refusing(folder),
            Path.Combine(folder.Path, "no-clone"));

        return (projects, projects.All.ShouldHaveSingleItem());
    }
}
