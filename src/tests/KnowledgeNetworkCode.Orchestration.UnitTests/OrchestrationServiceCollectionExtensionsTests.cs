using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Chats.ChatStorage;
using KnowledgeNetworkCode.Orchestration.ChatTurns;
using KnowledgeNetworkCode.Orchestration.Mcp;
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
    public void AddOrchestration_ChatSectionInTheUserFile_ReachesTheSettingsStore()
    {
        using var built = new ConfiguredListedBoards(
            """{ "Chat": { "Agent": "claude", "Model": "sonnet" } }""");

        var chat = built.Get<ISettingsStore>().Read().Chat;

        chat.Agent.ShouldBe("claude");
        chat.Model.ShouldBe("sonnet");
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

    [Fact]
    public void AddOrchestration_Always_OffersMoreOfAHeldResultInTheCatalogue()
    {
        using var built = new ConfiguredListedBoards(null);

        built.Get<CommandCatalogue>().Commands
            .ShouldContain(command => command.Name == "more_of_a_held_result");
    }

    [Fact]
    public void AddOrchestration_Always_RegistersOneChatEngineForTheWholeTool()
    {
        using var built = new ConfiguredListedBoards(null);

        built.Get<ChatEngine>().ShouldBeSameAs(built.Get<ChatEngine>());
    }

    [Fact]
    public void AddOrchestration_Always_RegistersOneHeldResultsForTheWholeTool()
    {
        using var built = new ConfiguredListedBoards(null);

        built.Get<HeldResults>().ShouldBeSameAs(built.Get<HeldResults>());
    }

    [Fact]
    public void AddOrchestration_Always_RegistersOneChatStoreForTheWholeTool()
    {
        var data = DataFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-data"));
        var user = UserFolder.Resolve(Path.Combine(Path.GetTempPath(), "kn-user"));
        var services = new ServiceCollection();

        services.AddOrchestration(
            Substitute.For<IConfiguration>(),
            data,
            user,
            new BoardOptions { Owner = "shipped", ProjectNumber = 5 });

        services.Count(service => service.ServiceType == typeof(ChatFileStore)).ShouldBe(1);
        services.Count(service => service.ServiceType == typeof(IChatStore)).ShouldBe(1);
        services.Single(service => service.ServiceType == typeof(ChatFileStore))
            .Lifetime.ShouldBe(ServiceLifetime.Singleton);
        services.Single(service => service.ServiceType == typeof(IChatStore))
            .Lifetime.ShouldBe(ServiceLifetime.Singleton);
    }

    [Fact]
    public void AddOrchestration_Always_OffersTheRunReadCommandsInTheCatalogue()
    {
        using var built = new ConfiguredListedBoards(null);
        var names = built.Get<CommandCatalogue>().Commands.Select(command => command.Name).ToList();

        names.ShouldContain("how_are_the_runs_going");
        names.ShouldContain("how_is_this_run_going");
        names.ShouldContain("what_is_waiting_on_the_person");
        names.ShouldContain("what_did_the_reviewers_find");
        names.ShouldContain("which_files_did_this_run_change");
        names.ShouldContain("what_does_this_card_say");
        names.ShouldContain("how_is_the_board_going");
    }

    [Fact]
    public void AddOrchestration_Always_OffersTheStepAndJudgeReadCommandsInTheCatalogue()
    {
        using var built = new ConfiguredListedBoards(null);
        var names = built.Get<CommandCatalogue>().Commands.Select(command => command.Name).ToList();

        names.ShouldContain("what_did_this_step_say");
        names.ShouldContain("what_did_the_judge_report");
    }

    [Fact]
    public void AddOrchestration_Always_RegistersTheTwoChatReadingCommandsForABoardChatOnly()
    {
        using var built = new ConfiguredListedBoards(null);
        var commands = built.Get<CommandCatalogue>().Commands;

        foreach (var name in new[] { "which_chats_were_held", "what_was_said_in_this_chat" })
        {
            var found = commands.Where(command => command.Name == name).ToList();

            found.Count.ShouldBe(1);
            found[0].OnlyForChatsAt.ShouldBe("board");
        }

        commands.Single(command => command.Name == "more_of_a_held_result")
            .OnlyForChatsAt.ShouldBeNull();
    }

    [Fact]
    public async Task AddOrchestration_Always_OffersTheTwoChatReadingCommandsOverTheRegisteredServerToABoardChatOnly()
    {
        using var built = new ConfiguredListedBoards(null);
        var body =
            """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}}""";
        var made = built.Get<McpCallers>().Make("Claude Code");

        var application = await built.Get<McpServer>().AnswerAsync(
            $"Bearer {made.Secret}",
            new McpRequest(body, "2026-07-28", "tools/list", null),
            CancellationToken.None);
        var applicationNames = JsonNode.Parse(application.Body!)!["result"]!["tools"]!.AsArray()
            .Select(tool => tool!["name"]!.GetValue<string>())
            .ToList();

        applicationNames.ShouldNotContain("which_chats_were_held");
        applicationNames.ShouldNotContain("what_was_said_in_this_chat");

        using var key = built.Get<ChatKeys>().Open("board-one", "board", _ => { });

        var board = await built.Get<McpServer>().AnswerAsync(
            $"Bearer {key.Secret}",
            new McpRequest(body, "2026-07-28", "tools/list", null),
            CancellationToken.None);
        var boardNames = JsonNode.Parse(board.Body!)!["result"]!["tools"]!.AsArray()
            .Select(tool => tool!["name"]!.GetValue<string>())
            .ToList();

        boardNames.ShouldContain("which_chats_were_held");
        boardNames.ShouldContain("what_was_said_in_this_chat");
    }

    [Fact]
    public async Task AddOrchestration_Always_RegistersTheMcpServerOverTheCatalogue()
    {
        using var built = new ConfiguredListedBoards(null);
        var made = built.Get<McpCallers>().Make("Claude Code");
        var body =
            """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}}""";

        var reply = await built.Get<McpServer>().AnswerAsync(
            $"Bearer {made.Secret}",
            new McpRequest(body, "2026-07-28", "tools/list", null),
            CancellationToken.None);

        var tools = JsonNode.Parse(reply.Body!)!["result"]!["tools"]!.AsArray();

        tools.ShouldContain(tool =>
            tool!["name"]!.GetValue<string>() == "why_is_this_run_waiting");
    }

    [Fact]
    public async Task AddOrchestration_Always_RegistersOneChatKeysForTheMcpServer()
    {
        using var built = new ConfiguredListedBoards(null);
        using var key = built.Get<ChatKeys>().Open("one", "card", _ => { });
        var body =
            """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}}""";

        var reply = await built.Get<McpServer>().AnswerAsync(
            $"Bearer {key.Secret}",
            new McpRequest(body, "2026-07-28", "tools/list", null),
            CancellationToken.None);

        reply.Status.ShouldBe(200);
    }

    [Fact]
    public void AddOrchestration_Always_RegistersOneChatLiveHub()
    {
        using var built = new ConfiguredListedBoards(null);

        built.Get<IChatLiveHub>().ShouldBeSameAs(built.Get<IChatLiveHub>());
    }

    [Fact]
    public void AddOrchestration_ChatSectionInTheUserFile_IsReadAsTheChatSetting()
    {
        using var built = new ConfiguredListedBoards(
            """{ "Chat": { "Agent": "claude", "Model": "sonnet" } }""");

        var chat = built.Get<IOptionsMonitor<ChatOptions>>().CurrentValue;

        chat.Agent.ShouldBe("claude");
        chat.Model.ShouldBe("sonnet");
    }

    [Fact]
    public void AddOrchestration_NoChatSection_LeavesTheChatSettingUnset()
    {
        using var built = new ConfiguredListedBoards(null);

        var chat = built.Get<IOptionsMonitor<ChatOptions>>().CurrentValue;

        chat.Agent.ShouldBeNull();
        chat.Model.ShouldBeNull();
    }

    [Fact]
    public void AddOrchestration_Always_RegistersOneChatCoordinator()
    {
        using var built = new ConfiguredListedBoards(null);

        built.Get<IChatCoordinator>().ShouldBeSameAs(built.Get<IChatCoordinator>());
    }

    private static IEnumerable<IPostConfigureOptions<T>> PostConfigures<T>(ServiceCollection services)
        where T : class =>
        services
            .Where(service => service.ServiceType == typeof(IPostConfigureOptions<T>))
            .Select(service => (IPostConfigureOptions<T>)service.ImplementationInstance!);
}
