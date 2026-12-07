using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using KnowledgeNetworkCode.Orchestration.Workspaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests;

public sealed class OrchestrationServiceCollectionExtensionsTests
{
    [Fact]
    public void AddOrchestration_Always_PutsWorkingCopiesAndOpencodeHomeInTheDataFolder()
    {
        // The two locations that were settings of their own before #538 must follow the data
        // folder whatever their section says, or a copy given another folder would still share them.
        var data = DataFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-data"));
        var user = UserFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-user"));
        var services = new ServiceCollection();

        services.AddOrchestration(
            Substitute.For<IConfiguration>(),
            data,
            user,
            new BoardOptions { Owner = "shipped", ProjectNumber = 5 });

        var workspaces = new WorkspaceOptions { Root = @"C:\somewhere-else" };
        var opencode = new OpencodeOptions { HomeFolder = @"C:\somewhere-else" };

        foreach (var after in PostConfigures<WorkspaceOptions>(services))
        {
            after.PostConfigure(Options.DefaultName, workspaces);
        }

        foreach (var after in PostConfigures<OpencodeOptions>(services))
        {
            after.PostConfigure(Options.DefaultName, opencode);
        }

        workspaces.ResolveRoot().ShouldBe(data.Workspaces);
        opencode.ResolveHome().ShouldBe(data.OpencodeHome);
    }

    [Fact]
    public void AddOrchestration_Always_ResolvesTheAgentStepRunnerAndItsResolveStep()
    {
        using var built = new ConfiguredListedBoards(null);

        built.Get<IAgentStepRunner>().ShouldNotBeNull();
        built.Get<ResolveStep>().ShouldNotBeNull();
    }

    [Fact]
    public void AddOrchestration_Always_OffersWhyIsThisRunWaitingInTheCatalogue()
    {
        using var built = new ConfiguredListedBoards(null);

        built.Get<CommandCatalogue>().Commands
            .ShouldContain(command => command.Name == "why_is_this_run_waiting");
    }

    private static IEnumerable<IPostConfigureOptions<T>> PostConfigures<T>(ServiceCollection services)
        where T : class =>
        services
            .Where(service => service.ServiceType == typeof(IPostConfigureOptions<T>))
            .Select(service => (IPostConfigureOptions<T>)service.ImplementationInstance!);
}
