using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KnowledgeNetwork.Api.Controllers;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Api.Controllers;

public sealed class ButtonsControllerTests
{
    [Fact]
    public async Task Post_HeadersOnTheRequest_HandsThemToTheButtonServer()
    {
        var server = new ButtonServer(NullLogger<ButtonServer>.Instance)
        {
            EngineAddress = "http://127.0.0.1:9",
        };
        var buttons = server.Open("run", 1);
        var token = buttons.Address.Split('/')[^2];
        var body = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "tools/call",
            @params = new
            {
                name = VerdictButton.Name,
                arguments = new { verdict = "MINOR" },
                _meta = new Dictionary<string, string>
                {
                    ["io.modelcontextprotocol/protocolVersion"] = "2026-07-28",
                },
            },
        });

        var context = new DefaultHttpContext();

        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        context.Request.Headers["MCP-Protocol-Version"] = "2026-07-28";
        context.Request.Headers["Mcp-Method"] = "tools/call";
        context.Request.Headers["Mcp-Name"] = VerdictButton.Name;

        var controller = new ButtonsController(server)
        {
            ControllerContext = new ControllerContext { HttpContext = context },
        };

        var result = await controller.Post(token, CancellationToken.None);

        result.ShouldBeOfType<ContentResult>().StatusCode.ShouldBe(200);
        buttons.Verdict.ShouldBe(ReviewVerdict.Minor);
    }
}
