using System.Text.Json;
using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Api.Controllers;
using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Mcp;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Api.Controllers;

public sealed class McpCallersControllerTests
{
    [Fact]
    public void Get_Always_ListsCallersWithoutFingerprintsAndGivesTheAddress()
    {
        using var folder = new TempFolder();
        var (callers, controller, _) = Built(folder);
        var made = callers.Make("Claude Code");

        var result = controller.Get().ShouldBeOfType<OkObjectResult>();
        var json = JsonOf(result.Value);

        json["address"]!.GetValue<string>().ShouldBe("http://127.0.0.1:5000/mcp");

        var listed = json["callers"]!.AsArray().Single()!;

        listed["id"]!.GetValue<string>().ShouldBe(made.Caller.Id);
        listed["name"]!.GetValue<string>().ShouldBe("Claude Code");
        listed["madeAt"].ShouldNotBeNull();
        listed["fingerprint"].ShouldBeNull();
    }

    [Fact]
    public void Get_EngineAddressNotKnown_GivesNoAddress()
    {
        using var folder = new TempFolder();
        var callers = NewCallers(folder);
        var controller = new McpCallersController(
            callers,
            new HeldResults(),
            new ButtonServer(NullLogger<ButtonServer>.Instance),
            NullLogger<McpCallersController>.Instance);

        var result = controller.Get().ShouldBeOfType<OkObjectResult>();

        JsonOf(result.Value)["address"].ShouldBeNull();
    }

    [Fact]
    public void Post_NewName_AnswersTheSecretOnce()
    {
        using var folder = new TempFolder();
        var (callers, controller, _) = Built(folder);

        var result = controller.Post(new McpCallerRequest("Claude Code"))
            .ShouldBeOfType<OkObjectResult>();
        var json = JsonOf(result.Value);
        var secret = json["secret"]!.GetValue<string>();

        json["id"].ShouldNotBeNull();
        json["name"]!.GetValue<string>().ShouldBe("Claude Code");
        json["madeAt"].ShouldNotBeNull();
        secret.ShouldMatch("^knc_[0-9a-f]{64}$");
        callers.Find(secret).ShouldNotBeNull().Name.ShouldBe("Claude Code");

        var listed = JsonOf(controller.Get().ShouldBeOfType<OkObjectResult>().Value);

        listed.ToJsonString().ShouldNotContain(secret, Case.Sensitive);
    }

    [Theory]
    [InlineData(null, "A name is needed, so you can tell your AI applications apart.")]
    [InlineData("   ", "A name is needed, so you can tell your AI applications apart.")]
    [InlineData("taken", "There is already an AI application called 'taken'.")]
    public void Post_RefusedOrMissingName_Answers400WithTheSentence(string? name, string sentence)
    {
        using var folder = new TempFolder();
        var (callers, controller, _) = Built(folder);

        callers.Make("Taken");

        var result = controller.Post(new McpCallerRequest(name))
            .ShouldBeOfType<BadRequestObjectResult>();

        JsonOf(result.Value)["error"]!.GetValue<string>().ShouldBe(sentence);
    }

    [Fact]
    public void Delete_KnownId_Answers204AndTheSecretStopsFinding()
    {
        using var folder = new TempFolder();
        var (callers, controller, _) = Built(folder);
        var made = callers.Make("Claude Code");

        controller.Delete(made.Caller.Id).ShouldBeOfType<NoContentResult>();

        callers.Find(made.Secret).ShouldBeNull();
    }

    [Fact]
    public void Delete_KnownId_DropsTheCallersHeldResults()
    {
        using var folder = new TempFolder();
        var (callers, controller, held) = Built(folder);
        var made = callers.Make("Claude Code");
        var handle = held.Hold(made.Caller.Id, "the held answer");

        controller.Delete(made.Caller.Id).ShouldBeOfType<NoContentResult>();

        held.Find(made.Caller.Id, handle).ShouldBeNull();
    }

    [Fact]
    public void Delete_UnknownId_Answers404WithTheSentence()
    {
        using var folder = new TempFolder();
        var (_, controller, _) = Built(folder);

        var result = controller.Delete("000000000000")
            .ShouldBeOfType<NotFoundObjectResult>();

        JsonOf(result.Value)["error"]!.GetValue<string>()
            .ShouldBe("There is no AI application with that id.");
    }

    [Fact]
    public void Post_FileCannotBeWritten_Answers500()
    {
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(folder.Path);
        Directory.CreateDirectory(data.McpCallers);
        var callers = NewCallers(folder);
        var controller = new McpCallersController(
            callers,
            new HeldResults(),
            new ButtonServer(NullLogger<ButtonServer>.Instance) { EngineAddress = "http://127.0.0.1:5000" },
            NullLogger<McpCallersController>.Instance);

        var result = controller.Post(new McpCallerRequest("Claude Code"))
            .ShouldBeOfType<ObjectResult>();

        result.StatusCode.ShouldBe(500);
        JsonOf(result.Value)["error"]!.GetValue<string>()
            .ShouldStartWith("The secret could not be saved:", Case.Sensitive);
        callers.All.ShouldBeEmpty();
    }

    private static (McpCallers Callers, McpCallersController Controller, HeldResults Held) Built(
        TempFolder folder)
    {
        var callers = NewCallers(folder);
        var held = new HeldResults();
        var controller = new McpCallersController(
            callers,
            held,
            new ButtonServer(NullLogger<ButtonServer>.Instance) { EngineAddress = "http://127.0.0.1:5000" },
            NullLogger<McpCallersController>.Instance);

        return (callers, controller, held);
    }

    private static McpCallers NewCallers(TempFolder folder) =>
        new(DataFolder.Resolve(folder.Path), TimeProvider.System, NullLogger<McpCallers>.Instance);

    private static JsonNode JsonOf(object? value) =>
        JsonNode.Parse(JsonSerializer.Serialize(
            value, new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
}
