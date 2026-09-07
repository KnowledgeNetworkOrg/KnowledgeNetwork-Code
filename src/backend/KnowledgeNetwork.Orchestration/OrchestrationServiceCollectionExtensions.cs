using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace KnowledgeNetwork.Orchestration;

/// <summary>Registers everything this module needs in one call, so hosts stay unaware of its parts.</summary>
public static class OrchestrationServiceCollectionExtensions
{
    public static IServiceCollection AddOrchestration(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<BoardOptions>(configuration.GetSection(BoardOptions.SectionName));
        services.Configure<WorkspaceOptions>(configuration.GetSection(WorkspaceOptions.SectionName));

        // All stateless wrappers around an external process, so a single instance is enough.
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IGhCliRunner, GhCliRunner>();
        services.AddSingleton<IGitRunner, GitRunner>();
        services.AddSingleton<IGitHubBoardClient, GitHubBoardClient>();

        // Also one instance, for a different reason: it serialises work per repository, so
        // that two runs starting together cannot both decide a clone is missing.
        services.AddSingleton<IWorkspaceProvider, WorkspaceProvider>();

        return services;
    }
}
