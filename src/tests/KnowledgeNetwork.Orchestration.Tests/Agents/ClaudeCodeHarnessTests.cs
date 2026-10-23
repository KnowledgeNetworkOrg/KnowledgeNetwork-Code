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
    public async Task ChoicesAsync_ClaudeCodeAvailable_OffersTheFourAliases()
    {
        var entry = await Harness(HealthyMachine()).ChoicesAsync("claude");

        entry.Available.ShouldBeTrue();
        entry.UnavailableReason.ShouldBeNull();
        entry.Models.ShouldBe(["fable", "opus", "sonnet", "haiku"]);
        entry.DefaultModel.ShouldBe("sonnet");
        entry.Efforts.ShouldBe(["low", "medium", "high", "xhigh", "max"]);
        entry.DefaultEffort.ShouldBe("xhigh");
    }

    [Fact]
    public async Task ChoicesAsync_ClaudeCodeConfiguredAlias_DoesNotRepeatIt()
    {
        var entry = await Harness(HealthyMachine(), model: "opus").ChoicesAsync("claude");

        entry.Models.ShouldBe(["fable", "opus", "sonnet", "haiku"]);
        entry.DefaultModel.ShouldBe("opus");
    }

    [Fact]
    public async Task ChoicesAsync_ClaudeCodeConfiguredFullName_AddsItAndMarksItDefault()
    {
        // A full model name is not an alias, but it is what the person configured, and the list
        // never second-guesses that.
        var entry = await Harness(HealthyMachine(), model: "claude-sonnet-5").ChoicesAsync("claude");

        entry.Models.ShouldBe(["fable", "opus", "sonnet", "haiku", "claude-sonnet-5"]);
        entry.DefaultModel.ShouldBe("claude-sonnet-5");
    }

    [Fact]
    public async Task ChoicesAsync_ClaudeCodeConfiguredEffortNotListed_AddsItAndMarksItDefault()
    {
        // The board sends its preselected effort as a choice, so a configured effort missing from
        // the list would refuse every start from the board.
        var entry = await Harness(HealthyMachine(), effort: "ultra").ChoicesAsync("claude");

        entry.Efforts.ShouldBe(["low", "medium", "high", "xhigh", "max", "ultra"]);
        entry.DefaultEffort.ShouldBe("ultra");
    }

    [Fact]
    public async Task ChoicesAsync_ClaudeCodeVersionFails_ListedUnavailable()
    {
        var machine = HealthyMachine()
            .Answers("claude", new ProcessResult(1, "", "Something went wrong.\n"));

        var entry = await Harness(machine).ChoicesAsync("claude");

        AssertUnavailable(entry, expectedDefault: "sonnet");
    }

    [Fact]
    public async Task ChoicesAsync_ClaudeCodeCannotStart_ListedUnavailable()
    {
        var machine = HealthyMachine().CannotStart("claude");

        var entry = await Harness(machine).ChoicesAsync("claude");

        AssertUnavailable(entry, expectedDefault: "sonnet");
    }

    [Fact]
    public async Task ChoicesAsync_Always_GivesUpOnTheProgramAfterTenSeconds()
    {
        var machine = HealthyMachine();

        await Harness(machine).ChoicesAsync("claude");

        machine.Requests.ShouldHaveSingleItem().Timeout.ShouldBe(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task ChoicesAsync_Always_AsksTheProgramForItsVersion()
    {
        var machine = HealthyMachine();

        await Harness(machine).ChoicesAsync("claude");

        machine.Requests
            .Any(request => request.FileName == "claude" && request.Arguments is ["--version"])
            .ShouldBeTrue("claude was not asked for its version");
    }

    [Fact]
    public async Task ChoicesAsync_Always_AsksTheProgramRunAsyncStarts()
    {
        var run = new CapturedStreamingProcessRunner();
        var asked = HealthyMachine();
        var harness = new ClaudeCodeHarness(
            run,
            asked,
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });
        await harness.ChoicesAsync("claude");

        asked.Requests.ShouldHaveSingleItem().FileName.ShouldBe(run.Launched!.FileName);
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

    private static PretendProcesses HealthyMachine() =>
        new PretendProcesses().Answers("claude", new ProcessResult(0, "2.1.269 (Claude Code)", ""));

    private static ClaudeCodeHarness Harness(
        PretendProcesses processes,
        string model = "sonnet",
        string effort = "xhigh") =>
        new(
            new CapturedStreamingProcessRunner(),
            processes,
            Options.Create(new AgentOptions { Model = model, Effort = effort }),
            NullLogger<ClaudeCodeHarness>.Instance);

    /// <summary>
    /// Nothing can be run, so nothing is offered, but the entry still says what it would have
    /// defaulted to, and says why in words rather than as an empty list.
    /// </summary>
    private static void AssertUnavailable(AgentEntry entry, string expectedDefault)
    {
        entry.Available.ShouldBeFalse();
        entry.UnavailableReason.ShouldNotBeNullOrWhiteSpace();
        entry.Models.ShouldBeEmpty();
        entry.DefaultModel.ShouldBe(expectedDefault);
        entry.Efforts.ShouldBeEmpty();
    }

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
