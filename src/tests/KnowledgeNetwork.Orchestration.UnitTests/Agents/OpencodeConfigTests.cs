using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Agents;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Agents;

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
}
