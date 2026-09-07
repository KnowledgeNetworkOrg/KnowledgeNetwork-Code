using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Processes;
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

        // All stateless wrappers around an external process, so a single instance is enough.
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IGhCliRunner, GhCliRunner>();
        services.AddSingleton<IGitRunner, GitRunner>();
        services.AddSingleton<IGitHubBoardClient, GitHubBoardClient>();

        return services;
    }
}
