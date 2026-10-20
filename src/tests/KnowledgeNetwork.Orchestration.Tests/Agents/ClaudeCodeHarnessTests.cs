using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Agents;

/// <summary>What the Claude Code harness puts on the command line.</summary>
public sealed class ClaudeCodeHarnessTests
{
    [Fact]
    public async Task RunAsync_RequestNamesAModel_PutsItOnTheCommandLine()
    {
        // A step's model is an override on the request (ADR-006), so it has to beat the configured
        // one rather than being ignored in favour of it.
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions { Model = "configured" }),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello", Model = "overridden" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--model");

        at.ShouldBeGreaterThanOrEqualTo(0, "the command line did not carry a model");
        arguments[at + 1].ShouldBe("overridden");
        arguments.ShouldNotContain("configured");
    }

    [Fact]
    public async Task RunAsync_RequestNamesNoModel_UsesTheConfiguredOne()
    {
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions { Model = "configured" }),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--model");

        at.ShouldBeGreaterThanOrEqualTo(0, "the command line did not carry a model");
        arguments[at + 1].ShouldBe("configured");
    }

    [Fact]
    public async Task RunAsync_RequestNamesAnEffort_PutsItOnTheCommandLine()
    {
        // A step's effort is an override on the request, so it has to beat the configured one.
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions { Effort = "low" }),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello", Effort = "max" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--effort");

        at.ShouldBeGreaterThanOrEqualTo(0, "the command line did not carry an effort");
        arguments[at + 1].ShouldBe("max");
    }

    [Fact]
    public async Task RunAsync_RequestNamesNoEffort_UsesTheConfiguredOne()
    {
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions { Effort = "low" }),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--effort");

        at.ShouldBeGreaterThanOrEqualTo(0, "the command line did not carry an effort");
        arguments[at + 1].ShouldBe("low");
    }

    [Fact]
    public async Task RunAsync_Always_ReadsOnlyTheProjectsSettings()
    {
        // Without this the person's own settings load, so their reply style and plugins reach every
        // run. The repository's settings must still load.
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--setting-sources");

        at.ShouldBeGreaterThanOrEqualTo(0, "--setting-sources was not passed");
        arguments[at + 1].ShouldBe("project");
    }

    [Fact]
    public async Task RunAsync_Always_ExcludesThePersonsOwnClaudeMd()
    {
        // Claude Code ignores a settings value that fails validation without a word, so only a real
        // agent proves this took; the value is asserted in the one form the trial measured.
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--settings");

        at.ShouldBeGreaterThanOrEqualTo(0, "--settings was not passed");

        var settings = JsonNode.Parse(arguments[at + 1])!.AsObject();
        var expected = Path.Combine(PersonalClaudeFolder(), "CLAUDE.md").Replace('\\', '/');

        settings["claudeMdExcludes"]!.AsArray()
            .Select(node => node!.GetValue<string>())
            .ShouldContain(expected);
        settings["autoMemoryEnabled"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    public async Task RunAsync_Always_PassesNoSettingsFile()
    {
        // A settings file would have to live somewhere, and the tool's own LocalAppData folder is
        // one a test must never write to.
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        process.Launched!.Arguments.ShouldNotContain(argument => File.Exists(argument));
    }

    [Fact]
    public async Task RunAsync_ButtonsAddressGiven_PassesItAsInlineMcpConfig()
    {
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest
        {
            WorkingDirectory = ".",
            Prompt = "hello",
            ButtonsAddress = "http://127.0.0.1:5000/buttons/abc/mcp",
        });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--mcp-config");

        at.ShouldBeGreaterThanOrEqualTo(0, "--mcp-config was not passed");

        var server = JsonNode.Parse(arguments[at + 1])!["mcpServers"]!["kncode"]!;

        server["type"]!.GetValue<string>().ShouldBe("http");
        server["url"]!.GetValue<string>().ShouldBe("http://127.0.0.1:5000/buttons/abc/mcp");

        // Inline as an argument, never a file: a path would land in the working copy.
        arguments.ShouldNotContain(argument => File.Exists(argument));
    }

    [Fact]
    public async Task RunAsync_NoButtonsAddress_PassesNoMcpConfig()
    {
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        process.Launched!.Arguments.ShouldNotContain("--mcp-config");
    }

    [Fact]
    public async Task RunAsync_Always_ListsToolsWithoutSearch()
    {
        // Without this Claude Code lists MCP tools by name only, and the agent has to search for the
        // button first, which it may skip.
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        process.Launched!.Environment!["ENABLE_TOOL_SEARCH"].ShouldBe("false");
    }

    [NeedsClaudeCliFact]
    public async Task RunAsync_RealClaudeWithButtons_PressesTheVerdict()
    {
        using var workspace = new TempFolder("kn-claude-buttons-");

        await File.WriteAllTextAsync(
            Path.Combine(workspace.Path, "discount.js"),
            "function applyDiscount(price, percent) {\n  return price - price * percent;\n}\n");

        var server = new ButtonServer(NullLogger<ButtonServer>.Instance);
        using var listener = ButtonListener.Start(server);
        using var buttons = server.Open("run", 1);

        var harness = new ClaudeCodeHarness(
            new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance),
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest
        {
            WorkingDirectory = workspace.Path,
            Prompt = "Review discount.js. applyDiscount(price, percent) should return price minus percent "
                + "percent of price. Press the submit_verdict button with your verdict, then reply with "
                + "your findings.",
            ButtonsAddress = buttons.Address,
            Timeout = TimeSpan.FromMinutes(5),
        });

        var pressed = buttons.Verdict;

        pressed.ShouldNotBeNull("the agent did not press the verdict button");
        pressed.ShouldBeOneOf(ReviewVerdict.Revise, ReviewVerdict.Minor);
    }

    [NeedsClaudeCliFact]
    public async Task RunAsync_RealClaude_LoadsNeitherThePersonsStyleNorTheirPlugins()
    {
        using var workspace = new TempFolder("kn-claude-");
        var before = PersonSetupFiles.LastWrites();
        var process = new TeeStreamingProcessRunner(
            new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance));
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest
        {
            WorkingDirectory = workspace.Path,
            Prompt = "Answer with the single word OK.",
            Timeout = TimeSpan.FromMinutes(5),
        });

        var init = InitLine(process.Lines);

        init.ShouldNotBeNull("the run produced no init line");
        init["output_style"]!.GetValue<string>().ShouldBe("default");

        var plugins = init["plugins"]!.AsArray();
        plugins.Count.ShouldBeGreaterThan(0, "the init line named no plugins");
        foreach (var plugin in plugins)
        {
            plugin!["source"]!.GetValue<string>().ShouldEndWith("@builtin");
        }

        PersonSetupFiles.AssertUnchanged(before);
    }

    [NeedsClaudeCliFact]
    public async Task RunAsync_RealClaude_DoesNotSeeThePersonsInstructions()
    {
        using var workspace = new TempFolder("kn-claude-");
        File.WriteAllText(
            Path.Combine(workspace.Path, "CLAUDE.md"),
            "# Stand-in Repository Rules\n\nThe repository's own instructions.\n");

        var before = PersonSetupFiles.LastWrites();
        var harness = new ClaudeCodeHarness(
            new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance),
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        var answer = await AnswerAsync(harness, new AgentRunRequest
        {
            WorkingDirectory = workspace.Path,
            Prompt = InstructionHeadingsPrompt,
            Timeout = TimeSpan.FromMinutes(5),
        });

        // The person's own CLAUDE.md opens with "Personal Agent Defaults", so on another person's
        // machine that heading is absent either way; what the test still proves is the repository's
        // file reaching the agent while theirs does not. Quoting is asked for rather than a yes or
        // no, because a model judging whether it saw a heading was measured to answer wrongly.
        answer.ShouldContain("Stand-in Repository Rules", customMessage: $"the agent answered: {answer}");
        answer.ShouldNotContain("Personal Agent Defaults", customMessage: $"the agent answered: {answer}");

        PersonSetupFiles.AssertUnchanged(before);
    }

    /// <summary>Shared with the opencode tests, which ask the same of their agent.</summary>
    internal const string InstructionHeadingsPrompt =
        "Quote the first heading line of every instruction file you were given, one per line, "
        + "exactly as written, and nothing else.";

    private static string PersonalClaudeFolder()
    {
        var configured = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");

        return string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude")
            : configured;
    }

    private static JsonObject? InitLine(IReadOnlyList<string> lines) =>
        lines
            .Select(line =>
            {
                try
                {
                    return JsonNode.Parse(line) as JsonObject;
                }
                catch (System.Text.Json.JsonException)
                {
                    return null;
                }
            })
            .OfType<JsonObject>()
            .FirstOrDefault(o => o["type"]?.GetValue<string>() == "system"
                              && o["subtype"]?.GetValue<string>() == "init");

    private static async Task<string> AnswerAsync(IAgentHarness harness, AgentRunRequest request)
    {
        string? answer = null;

        await foreach (var next in harness.RunAsync(request))
        {
            if (next is AgentRunFinished finished)
            {
                answer = finished.Text;
            }
        }

        return answer ?? "";
    }

    private static async Task Drain(IAgentHarness harness, AgentRunRequest request)
    {
        await foreach (var _ in harness.RunAsync(request))
        {
        }
    }
}
