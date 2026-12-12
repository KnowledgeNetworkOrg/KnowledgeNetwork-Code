using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

/// <summary>What the opencode configuration copies from the person's own.</summary>
public sealed class OpencodeConfigTests
{
    [Fact]
    public void PersonalProviders_FolderWithProvidersAndOtherSettings_CopiesOnlyTheProviders()
    {
        // Everything else of theirs — their MCP servers included — must stay out of a run.
        using var folder = new TempFolder("kn-opencode-");

        File.WriteAllText(
            Path.Combine(folder.Path, "opencode.jsonc"),
            """
            {
              // A comment, and a trailing comma.
              "provider": { "local": { "npm": "@ai-sdk/openai-compatible" } },
              "mcp": { "their-server": { "type": "local" } },
              "instructions": ["personal.md"],
              "plugin": ["their-plugin"],
            }
            """);

        var providers = OpencodeConfig.PersonalProviders(folder.Path);

        providers.Select(pair => pair.Key).ShouldBe(["provider"]);
        providers["provider"]!["local"].ShouldNotBeNull();
    }

    [Fact]
    public void PersonalProviders_TwoFiles_LaterFileWinsPerKey()
    {
        using var folder = new TempFolder("kn-opencode-");

        File.WriteAllText(
            Path.Combine(folder.Path, "config.json"),
            """{ "provider": { "winner": "config" } }""");

        File.WriteAllText(
            Path.Combine(folder.Path, "opencode.json"),
            """{ "provider": { "winner": "opencode" } }""");

        var providers = OpencodeConfig.PersonalProviders(folder.Path);

        providers["provider"]!["winner"]!.GetValue<string>().ShouldBe("opencode");
    }

    [Fact]
    public void PersonalProviders_NoFiles_ReturnsNothing()
    {
        using var folder = new TempFolder("kn-opencode-");

        OpencodeConfig.PersonalProviders(folder.Path).Count.ShouldBe(0);
    }

    [Fact]
    public void PersonalProviders_FileThatDoesNotParse_SkipsIt()
    {
        // A broken personal file must not fail every run, so it is skipped and the next read.
        using var folder = new TempFolder("kn-opencode-");

        File.WriteAllText(Path.Combine(folder.Path, "opencode.json"), "{ this is not json");
        File.WriteAllText(
            Path.Combine(folder.Path, "opencode.jsonc"),
            """{ "provider": { "local": {} } }""");

        var providers = OpencodeConfig.PersonalProviders(folder.Path);

        providers["provider"]!.AsObject().ContainsKey("local").ShouldBeTrue();
    }

    [Fact]
    public void PersonalProviders_FileThatCannotBeRead_SkipsIt()
    {
        // A file an editor holds open must not fail every run either.
        using var folder = new TempFolder("kn-opencode-");

        var held = Path.Combine(folder.Path, "opencode.json");
        File.WriteAllText(held, """{ "provider": { "held": {} } }""");
        File.WriteAllText(
            Path.Combine(folder.Path, "opencode.jsonc"),
            """{ "provider": { "local": {} } }""");

        JsonObject providers;

        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            providers = OpencodeConfig.PersonalProviders(folder.Path);
        }

        providers["provider"]!.AsObject().ContainsKey("local").ShouldBeTrue();
    }

    [Fact]
    public void Content_PersonalProviders_CarriesThemAndNoMcpServerOfThePersons()
    {
        // Only the providers are copied, so a personal MCP server never reaches a run.
        using var folder = new TempFolder("kn-opencode-");

        File.WriteAllText(
            Path.Combine(folder.Path, "opencode.json"),
            """{ "provider": { "local": {} }, "mcp": { "their-server": { "type": "local" } } }""");

        var personal = OpencodeConfig.PersonalProviders(folder.Path);
        var content = JsonNode
            .Parse(OpencodeConfig.Content("knowledge-network", "some/model", personal))!
            .AsObject();

        content["provider"].ShouldNotBeNull();
        content.ContainsKey("mcp").ShouldBeFalse();
    }

    [Fact]
    public void Content_Always_DeniesEverySkill()
    {
        // opencode 2 loads the skills in the person's .agents folder and has no switch to stop it,
        // so the agent is denied the skill tool instead.
        var content = JsonNode.Parse(OpencodeConfig.Content("knowledge-network", "some/model", []))!;

        content["agent"]!["knowledge-network"]!["permission"]!["skill"]!["*"]!.GetValue<string>().ShouldBe("deny");
    }

    [Fact]
    public void Content_CompactionPointSet_AddsTheModelLimit()
    {
        var content = JsonNode.Parse(
            OpencodeConfig.Content(
                "knowledge-network", "opencode-go/deepseek-v4.1-flash", [], null, 200_000))!;

        content["providers"]!["opencode-go"]!["models"]!["deepseek-v4.1-flash"]!["limit"]!["context"]!
            .GetValue<int>().ShouldBe(200_000);
    }

    [Fact]
    public void Content_CompactionPointSet_MergesThePersonsModelSettings()
    {
        var personal = JsonNode.Parse(
            """{"providers":{"local":{"models":{"some-model":{"name":"kept","limit":{"output":4096}}}}}}""")!
            .AsObject();

        var content = JsonNode.Parse(
            OpencodeConfig.Content("knowledge-network", "local/some-model", personal, null, 400_000))!;

        var model = content["providers"]!["local"]!["models"]!["some-model"]!;

        model["name"]!.GetValue<string>().ShouldBe("kept");
        model["limit"]!["output"]!.GetValue<int>().ShouldBe(4096);
        model["limit"]!["context"]!.GetValue<int>().ShouldBe(400_000);
    }

    [Fact]
    public void Content_CompactionPointWithVariant_UsesTheModelWithoutTheVariant()
    {
        var content = JsonNode.Parse(
            OpencodeConfig.Content(
                "knowledge-network", "opencode-go/deepseek-v4.1-flash#high", [], null, 200_000))!;

        content["providers"]!["opencode-go"]!["models"]!["deepseek-v4.1-flash"]!["limit"]!["context"]!
            .GetValue<int>().ShouldBe(200_000);
    }

    [Fact]
    public void Content_NoCompactionPoint_LeavesProvidersAlone()
    {
        var content = JsonNode.Parse(OpencodeConfig.Content("knowledge-network", "some/model", []))!;

        content.AsObject().ContainsKey("providers").ShouldBeFalse();
    }

    [Fact]
    public void Content_CompactionPointSetWithLegacyProvider_WritesTheLimitIntoTheProvider()
    {
        // A new providers entry beside an old provider one shadows it, dropping its package and
        // options. The point must go where the person already defined the provider.
        var personal = JsonNode.Parse(
            """{"provider":{"local":{"npm":"@ai-sdk/openai-compatible","models":{"some-model":{"name":"kept"}}}}}""")!
            .AsObject();

        var content = JsonNode.Parse(
            OpencodeConfig.Content("knowledge-network", "local/some-model", personal, null, 200_000))!;

        content["provider"]!["local"]!["models"]!["some-model"]!["limit"]!["context"]!
            .GetValue<int>().ShouldBe(200_000);
        content["provider"]!["local"]!["models"]!["some-model"]!["name"]!.GetValue<string>().ShouldBe("kept");
        content["provider"]!["local"]!["npm"]!.GetValue<string>().ShouldBe("@ai-sdk/openai-compatible");
        content.AsObject().ContainsKey("providers").ShouldBeFalse();
    }

    [Fact]
    public void Content_CompactionPointSetWithBothProviderKeys_WritesBoth()
    {
        var personal = JsonNode.Parse(
            """{"provider":{"local":{"models":{"some-model":{"name":"old"}}}},"providers":{"local":{"models":{"some-model":{"name":"new"}}}}}""")!
            .AsObject();

        var content = JsonNode.Parse(
            OpencodeConfig.Content("knowledge-network", "local/some-model", personal, null, 200_000))!;

        content["provider"]!["local"]!["models"]!["some-model"]!["limit"]!["context"]!
            .GetValue<int>().ShouldBe(200_000);
        content["providers"]!["local"]!["models"]!["some-model"]!["limit"]!["context"]!
            .GetValue<int>().ShouldBe(200_000);
        content["provider"]!["local"]!["models"]!["some-model"]!["name"]!.GetValue<string>().ShouldBe("old");
        content["providers"]!["local"]!["models"]!["some-model"]!["name"]!.GetValue<string>().ShouldBe("new");
    }

    [Fact]
    public void Content_CompactionPointSet_KeepsAutomaticCompactionOn()
    {
        // A configuration that already turns compaction off must not make the point inert.
        var personal = JsonNode.Parse("""{"compaction":{"auto":false}}""")!.AsObject();

        var content = JsonNode.Parse(
            OpencodeConfig.Content(
                "knowledge-network", "opencode-go/deepseek-v4.1-flash", personal, null, 200_000))!;

        content["compaction"]!["auto"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public void Content_CompactionPointWithoutProviderModel_LeavesTheProvidersAloneAndWarns()
    {
        // A bare model name has no provider entry to put a limit on. The launch still works, but
        // the person must be able to find out why the point had no effect.
        var log = new RecordingLogger<OpencodeHarness>();

        var content = JsonNode.Parse(
            OpencodeConfig.Content(
                "knowledge-network", "plain-model", [], null, 200_000, log))!;

        content.AsObject().ContainsKey("providers").ShouldBeFalse();
        content.AsObject().ContainsKey("compaction").ShouldBeFalse();

        var warning = log.Entries.ShouldHaveSingleItem();

        warning.Level.ShouldBe(LogLevel.Warning);
        warning.Message.ShouldContain("plain-model", Case.Sensitive);
    }

    [Fact]
    public void Content_NoCompactionPoint_KeepsThePersonsProviders()
    {
        var personal = JsonNode.Parse("""{"providers":{"local":{"models":{"m":{}}}}}""")!.AsObject();

        var content = JsonNode.Parse(OpencodeConfig.Content("knowledge-network", "some/model", personal))!;

        content["providers"]!["local"].ShouldNotBeNull();
        content.AsObject().ContainsKey("compaction").ShouldBeFalse();
    }

    [Fact]
    public void ChatContent_Always_DeniesEverythingThenAllowsOnlyTheCodeToolAndTheServer()
    {
        var content = JsonNode.Parse(
            OpencodeConfig.ChatContent("http://127.0.0.1:5000/mcp", "knc_secret", []))!;
        var permissions = content["permissions"]!.AsArray();

        permissions.Count.ShouldBe(3);

        permissions[0]!["action"]!.GetValue<string>().ShouldBe("*");
        permissions[0]!["resource"]!.GetValue<string>().ShouldBe("*");
        permissions[0]!["effect"]!.GetValue<string>().ShouldBe("deny");

        permissions[1]!["action"]!.GetValue<string>().ShouldBe("execute");
        permissions[1]!["resource"]!.GetValue<string>().ShouldBe("*");
        permissions[1]!["effect"]!.GetValue<string>().ShouldBe("allow");

        permissions[2]!["action"]!.GetValue<string>().ShouldBe("kncode*");
        permissions[2]!["resource"]!.GetValue<string>().ShouldBe("*");
        permissions[2]!["effect"]!.GetValue<string>().ShouldBe("allow");

        var text = content.ToJsonString();

        text.Split("allow", StringSplitOptions.None).Length.ShouldBe(3);
        text.ShouldNotContain("bash", Case.Insensitive);
        text.ShouldNotContain("edit", Case.Insensitive);
        text.ShouldNotContain("webfetch", Case.Insensitive);
        text.ShouldNotContain("skill", Case.Insensitive);
    }

    [Fact]
    public void ChatContent_Always_DefinesOneRemoteServerWithTheSecretInItsHeader()
    {
        var content = JsonNode.Parse(
            OpencodeConfig.ChatContent("http://127.0.0.1:5000/mcp", "knc_secret", []))!;
        var servers = content["mcp"]!["servers"]!.AsObject();

        servers.Count.ShouldBe(1);

        var server = servers["kncode"]!.AsObject();

        server["type"]!.GetValue<string>().ShouldBe("remote");
        server["url"]!.GetValue<string>().ShouldBe("http://127.0.0.1:5000/mcp");
        server["headers"]!["Authorization"]!.GetValue<string>().ShouldBe("Bearer knc_secret");
        content.AsObject()["mcp"]!.AsObject().ContainsKey("kncode").ShouldBeFalse();
        content.AsObject().ContainsKey("agent").ShouldBeFalse();
    }

    [Fact]
    public void ChatContent_PersonalProviders_CarriesThemAndNoMcpServerOfThePersons()
    {
        // Only the providers are copied, so a personal MCP server never reaches a chat.
        using var folder = new TempFolder("kn-opencode-");

        File.WriteAllText(
            Path.Combine(folder.Path, "opencode.json"),
            """{ "provider": { "local": {} }, "mcp": { "their-server": { "type": "local" } } }""");

        var personal = OpencodeConfig.PersonalProviders(folder.Path);
        var content = JsonNode
            .Parse(OpencodeConfig.ChatContent("http://127.0.0.1:5000/mcp", "knc_secret", personal))!
            .AsObject();

        content["provider"].ShouldNotBeNull();
        content["mcp"]!["servers"]!.AsObject().Count.ShouldBe(1);
        content["mcp"]!["servers"]!["kncode"].ShouldNotBeNull();
        content["mcp"]!["servers"]!["their-server"].ShouldBeNull();
    }
}
