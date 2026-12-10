using System.Text;
using KnowledgeNetworkCode.Api.Controllers;
using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Mcp;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Api.Controllers;

public sealed class McpControllerTests
{
    private const string Version2026 = "2026-07-28";

    private const string ToolsList =
        """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}}""";

    [Fact]
    public async Task Post_ValidSecretAndHeaders_HandsThemToTheMcpServer()
    {
        using var folder = new TempFolder();
        var callers = Callers(folder);
        var made = callers.Make("Claude Code");

        var controller = Controller(Server(callers), ToolsList, $"Bearer {made.Secret}");

        var result = await controller.Post(CancellationToken.None);

        var content = result.ShouldBeOfType<ContentResult>();

        content.StatusCode.ShouldBe(200);
        content.Content!.ShouldContain("echo", Case.Sensitive);
    }

    [Fact]
    public async Task Post_NoSecret_Answers401WithTheBearerChallenge()
    {
        using var folder = new TempFolder();
        var controller = Controller(Server(Callers(folder)), ToolsList);

        var result = await controller.Post(CancellationToken.None);

        result.ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(401);
        controller.Response.Headers["WWW-Authenticate"].ToString().ShouldBe("Bearer");
    }

    [Fact]
    public void Get_Always_Answers405()
    {
        using var folder = new TempFolder();
        var controller = Controller(Server(Callers(folder)), ToolsList);

        controller.Get().ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(405);
    }

    private static McpCallers Callers(TempFolder folder) =>
        new(DataFolder.Resolve(folder.Path), TimeProvider.System, NullLogger<McpCallers>.Instance);

    private static McpServer Server(McpCallers callers) =>
        new(
            new CommandCatalogue(
                [new EchoCommand()],
                NullLogger<CommandCatalogue>.Instance,
                new HeldResults()),
            callers,
            NullLogger<McpServer>.Instance);

    private static McpController Controller(McpServer server, string body, string? authorization = null)
    {
        var context = new DefaultHttpContext();

        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        context.Request.Headers["MCP-Protocol-Version"] = Version2026;
        context.Request.Headers["Mcp-Method"] = "tools/list";

        if (authorization is not null)
        {
            context.Request.Headers["Authorization"] = authorization;
        }

        return new McpController(server)
        {
            ControllerContext = new ControllerContext { HttpContext = context },
        };
    }

    private sealed class EchoCommand : ICommand
    {
        public CommandDescription Description { get; } = new(
            "echo",
            "Echoes its input.",
            CommandGroup.Read,
            []);

        public Task<CommandAnswer> RunAsync(CommandCall call, CancellationToken cancellationToken) =>
            Task.FromResult(CommandAnswer.Of(new { }));
    }
}
