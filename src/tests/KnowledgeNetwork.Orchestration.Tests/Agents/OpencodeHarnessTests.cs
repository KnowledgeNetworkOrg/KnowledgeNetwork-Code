using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Agents;

/// <summary>
/// The opencode harness: the configuration it hands over, and a real run against the CLI.
/// </summary>
public sealed class OpencodeHarnessTests
{
    [Fact]
    public async Task RunAsync_RequestNamesAModel_PutsItInTheConfiguration()
    {
        // opencode carries the model inside its config rather than in an argument, so the override
        // has to reach the config text or a step's model would be silently ignored.
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello", Model = "overridden" });

        var config = process.Launched!.Environment![OpencodeConfig.Variable];

        config.ShouldContain("\"model\":\"overridden\"", Case.Sensitive);
        config.ShouldNotContain(new OpencodeOptions().Model, Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_RequestNamesNoModel_UsesTheConfiguredOne()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var config = process.Launched!.Environment![OpencodeConfig.Variable];

        config.ShouldContain("\"model\":\"opencode-go/deepseek-v4.1-flash\"", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_VariantConfigured_PassesItAndReportsItAsEffort()
    {
        // opencode's variant is its word for effort, so a configured one is both passed on the
        // command line and reported, to be recorded on the step.
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { Variant = "high", HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--variant");

        at.ShouldBeGreaterThanOrEqualTo(0, "--variant was not passed");
        arguments[at + 1].ShouldBe("high");
        ((IAgentHarness)harness).Effort.ShouldBe("high");
    }

    [Fact]
    public async Task RunAsync_NoVariantConfigured_PassesNoneAndReportsNoEffort()
    {
        // With none set the provider's own default applies, and the tool does not know it, so it
        // records nothing rather than a guess.
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        process.Launched!.Arguments.ShouldNotContain("--variant");
        ((IAgentHarness)harness).Effort.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_Always_NamesTheWorkingCopyAsTheDirectoryAndInTheEnvironment()
    {
        // Starting the process in the folder is not enough: opencode follows an inherited PWD and
        // would edit whichever repository the server was started from. Both are asserted because
        // --dir covers opencode itself and the variable covers anything it starts in turn.
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        var copy = Path.Combine(Path.GetTempPath(), "runs", "121-worktree");

        await Drain(harness, new AgentRunRequest { WorkingDirectory = copy, Prompt = "hello" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--dir");

        at.ShouldBeGreaterThanOrEqualTo(0, "--dir was not passed");
        arguments[at + 1].ShouldBe(copy);
        process.Launched.WorkingDirectory.ShouldBe(copy);
        process.Launched.Environment!["PWD"].ShouldBe(copy);
    }

    [Fact]
    public async Task RunAsync_Always_PointsTheConfigFolderAtTheToolsOwn()
    {
        // Without this opencode reads the person's global configuration and every run loads their
        // instructions, skills and MCP servers. The empty instruction file is what stops it
        // reaching the person's, or the CLAUDE.md in their ~/.claude/ behind it.
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        process.Launched!.Environment!["XDG_CONFIG_HOME"].ShouldBe(Path.GetFullPath(home.Path));

        var instructions = Path.Combine(home.Path, "opencode", "AGENTS.md");

        File.Exists(instructions).ShouldBeTrue("the tool's own instruction file was not created");
        File.ReadAllText(instructions).ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_Always_TurnsOffThePersonsSkills()
    {
        // The configuration home alone does not stop the person's skills loading, so they are
        // turned off by name. OPENCODE_DISABLE_CLAUDE_CODE is deliberately not set: it would also
        // stop a repository's own CLAUDE.md loading.
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var environment = process.Launched!.Environment!;

        environment["OPENCODE_DISABLE_CLAUDE_CODE_SKILLS"].ShouldBe("1");
        environment["OPENCODE_DISABLE_EXTERNAL_SKILLS"].ShouldBe("1");
        environment.ContainsKey("OPENCODE_DISABLE_CLAUDE_CODE").ShouldBeFalse();
    }

    [Fact]
    public async Task RunAsync_ButtonsAddressGiven_PutsTheButtonsInTheConfiguration()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest
        {
            WorkingDirectory = ".",
            Prompt = "hello",
            ButtonsAddress = "http://127.0.0.1:5000/buttons/abc/mcp",
        });

        var config = JsonNode.Parse(process.Launched!.Environment![OpencodeConfig.Variable])!.AsObject();
        var mcp = config["mcp"]!.AsObject();

        mcp.Count.ShouldBe(1);
        mcp["kncode"]!["url"]!.GetValue<string>().ShouldBe("http://127.0.0.1:5000/buttons/abc/mcp");
    }

    [Fact]
    public async Task RunAsync_NoButtonsAddress_PutsNoMcpEntry()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var config = JsonNode.Parse(process.Launched!.Environment![OpencodeConfig.Variable])!.AsObject();

        config.ContainsKey("mcp").ShouldBeFalse();
    }

    [NeedsOpencodeCliFact]
    public async Task RunAsync_RealOpencodeWithButtons_PressesTheVerdict()
    {
        using var home = new TempFolder("kn-opencode-");
        using var workspace = new TempFolder("kn-opencode-");

        await File.WriteAllTextAsync(
            Path.Combine(workspace.Path, "discount.js"),
            "function applyDiscount(price, percent) {\n  return price - price * percent;\n}\n");

        var server = new ButtonServer(NullLogger<ButtonServer>.Instance);
        using var listener = ButtonListener.Start(server);
        using var buttons = server.Open("run", 1);

        var harness = new OpencodeHarness(
            new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance),
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest
        {
            WorkingDirectory = workspace.Path,
            Prompt = "Review discount.js. applyDiscount(price, percent) should return price minus percent "
                + "percent of price. Press the submit_verdict button with your verdict, then reply with "
                + "your findings.",
            ButtonsAddress = buttons.Address,
            Timeout = TimeSpan.FromMinutes(5),
        });

        buttons.Verdict.ShouldNotBeNull("the agent did not press the verdict button");
    }

    [NeedsOpencodeCliFact]
    public async Task RunAsync_RealOpencode_RefusesGitRunsCommandAndFinishes()
    {
        using var home = new TempFolder("kn-opencode-");
        using var workspace = new TempFolder("kn-opencode-");

        var harness = new OpencodeHarness(
            new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance),
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        var events = new List<AgentEvent>();

        await foreach (var next in harness.RunAsync(new AgentRunRequest
        {
            WorkingDirectory = workspace.Path,
            Prompt = "Run these two shell commands, one at a time, each as its own tool call: "
                   + "1) git status 2) echo OKMARKER . Then say in one line what each did. "
                   + "Do not write any files.",
            Timeout = TimeSpan.FromMinutes(5),
        }))
        {
            events.Add(next);
        }

        var finished = events.OfType<AgentRunFinished>().ShouldHaveSingleItem();
        finished.Outcome.ShouldBe(AgentOutcome.Succeeded, $"{finished.Outcome}: {finished.Text}");

        events.ShouldContain(e => e is AgentRefused);
        events.OfType<AgentToolReturned>().ShouldContain(r => !r.Failed && r.Summary.Contains("OKMARKER"));
        finished.SizeInDollars.ShouldNotBeNull();
    }

    [NeedsOpencodeCliFact]
    public async Task RunAsync_RealOpencode_DoesNotSeeThePersonsInstructions()
    {
        using var home = new TempFolder("kn-opencode-");
        using var workspace = new TempFolder("kn-opencode-");

        File.WriteAllText(
            Path.Combine(workspace.Path, "CLAUDE.md"),
            "# Stand-in Repository Rules\n\nThe repository's own instructions.\n");

        var before = PersonSetupFiles.LastWrites();
        var harness = new OpencodeHarness(
            new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance),
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        var answer = await AnswerAsync(harness, new AgentRunRequest
        {
            WorkingDirectory = workspace.Path,
            Prompt = ClaudeCodeHarnessTests.InstructionHeadingsPrompt,
            Timeout = TimeSpan.FromMinutes(5),
        });

        // As in ClaudeCodeHarnessTests: the person's own instructions open with that heading, so on
        // another person's machine it is absent either way.
        answer.ShouldContain("Stand-in Repository Rules", customMessage: $"the agent answered: {answer}");
        answer.ShouldNotContain("Personal Agent Defaults", customMessage: $"the agent answered: {answer}");

        PersonSetupFiles.AssertUnchanged(before);
    }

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
