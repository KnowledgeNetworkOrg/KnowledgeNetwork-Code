using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Agents;

/// <summary>
/// The opencode harness: the configuration it hands over, and a real run against the CLI.
/// </summary>
public sealed class OpencodeHarnessTests
{
    /// <summary>A full path, which <see cref="OpencodeExecutable.Resolve"/> returns as given.</summary>
    private const string OpencodePath = "/pretend/opencode";

    /// <summary>
    /// What <c>opencode models</c> prints: one provider/model per line. The blank and whitespace-only
    /// lines and the Windows line endings are there on purpose, so the parse is held to them.
    /// </summary>
    private const string OpencodeOutput =
        "opencode/big-pickle\r\n" +
        "\r\n" +
        "anthropic/claude-sonnet-4-5\r\n" +
        "   \r\n" +
        "openai/gpt-5\r\n";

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
    public async Task RunAsync_ResumeSessionGiven_ContinuesThatSessionWithTheSameLaunch()
    {
        // The one extra ask for a missing answer continues the first run's session, and everything
        // else about the launch is the first run's: the agent, the folder and the buttons in the
        // configuration handed over in the environment.
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { Variant = "high", HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        var first = new AgentRunRequest
        {
            WorkingDirectory = ".",
            Prompt = "hello",
            ButtonsAddress = "http://127.0.0.1:5000/buttons/abc/mcp",
        };

        await Drain(harness, first);

        var firstArguments = process.Launched!.Arguments.ToList();
        var firstConfig = process.Launched.Environment![OpencodeConfig.Variable];

        await Drain(harness, first with { ResumeSessionId = "ses_abc123", Prompt = "press it" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--session");

        at.ShouldBeGreaterThanOrEqualTo(0, "--session was not passed");
        arguments[at + 1].ShouldBe("ses_abc123");
        arguments.Where(argument => argument != "--session" && argument != "ses_abc123").ShouldBe(firstArguments);
        process.Launched.Environment![OpencodeConfig.Variable].ShouldBe(firstConfig);
        process.Launched.StandardInput.ShouldBe("press it");
    }

    [Fact]
    public async Task RunAsync_NoResumeSession_PassesNoSession()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        process.Launched!.Arguments.ShouldNotContain("--session");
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
    public async Task RunAsync_RequestNamesAnEffort_PassesItAsTheVariant()
    {
        // A step's effort beats the configured variant, the same rule Claude Code follows.
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { Variant = "high", HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello", Effort = "max" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--variant");

        at.ShouldBeGreaterThanOrEqualTo(0, "--variant was not passed");
        arguments[at + 1].ShouldBe("max");
        arguments.ShouldNotContain("high");
    }

    [Fact]
    public async Task RunAsync_RequestNamesAnEffortWithNoVariantConfigured_PassesIt()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello", Effort = "max" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--variant");

        at.ShouldBeGreaterThanOrEqualTo(0, "--variant was not passed");
        arguments[at + 1].ShouldBe("max");
    }

    [Fact]
    public async Task ChoicesAsync_OpencodeOutput_ListsEveryNonBlankLineAsAModel()
    {
        var entry = await ChoicesHarness(HealthyMachine()).ChoicesAsync("opencode");

        entry.Available.ShouldBeTrue();
        entry.UnavailableReason.ShouldBeNull();
        entry.Models.ShouldBe(["opencode/big-pickle", "anthropic/claude-sonnet-4-5", "openai/gpt-5"]);
        entry.DefaultModel.ShouldBe("anthropic/claude-sonnet-4-5");
        entry.Efforts.ShouldBeEmpty();
        entry.DefaultEffort.ShouldBeEmpty();
    }

    [Fact]
    public async Task ChoicesAsync_OpencodeConfiguredModelNotPrinted_AddsItAndMarksItDefault()
    {
        var entry = await ChoicesHarness(HealthyMachine(), model: "local/custom-model").ChoicesAsync("opencode");

        entry.Models.ShouldBe(
            ["opencode/big-pickle", "anthropic/claude-sonnet-4-5", "openai/gpt-5", "local/custom-model"]);
        entry.DefaultModel.ShouldBe("local/custom-model");
    }

    [Fact]
    public async Task ChoicesAsync_OpencodeCannotStart_ListedUnavailable()
    {
        var machine = HealthyMachine().CannotStart(OpencodePath);

        var entry = await ChoicesHarness(machine).ChoicesAsync("opencode");

        AssertUnavailable(entry, expectedDefault: "anthropic/claude-sonnet-4-5");
    }

    [Fact]
    public async Task ChoicesAsync_OpencodeExitsWithError_ListedUnavailableWithItsComplaint()
    {
        var machine = HealthyMachine()
            .Answers(OpencodePath, new ProcessResult(1, "", "No providers are configured.\n"));

        var entry = await ChoicesHarness(machine).ChoicesAsync("opencode");

        AssertUnavailable(entry, expectedDefault: "anthropic/claude-sonnet-4-5");

        // The exit code alone would send a person to a terminal to find out what it meant.
        var reason = entry.UnavailableReason.ShouldNotBeNull();

        reason.ShouldContain("code 1", Case.Sensitive);
        reason.ShouldContain("No providers are configured.", Case.Sensitive);
    }

    [Fact]
    public async Task ChoicesAsync_OpencodePrintsNothing_ListedUnavailable()
    {
        var machine = HealthyMachine()
            .Answers(OpencodePath, new ProcessResult(0, "\r\n  \r\n", ""));

        var entry = await ChoicesHarness(machine).ChoicesAsync("opencode");

        AssertUnavailable(entry, expectedDefault: "anthropic/claude-sonnet-4-5");
    }

    [Fact]
    public async Task ChoicesAsync_VariantConfigured_OffersItAsTheOneEffortAndTheDefault()
    {
        var entry = await ChoicesHarness(HealthyMachine(), variant: "high").ChoicesAsync("opencode");

        entry.Efforts.ShouldBe(["high"]);
        entry.DefaultEffort.ShouldBe("high");
    }

    [Fact]
    public async Task ChoicesAsync_NoVariantConfigured_OffersNoEffort()
    {
        var entry = await ChoicesHarness(HealthyMachine()).ChoicesAsync("opencode");

        entry.Efforts.ShouldBeEmpty();
        entry.DefaultEffort.ShouldBeEmpty();
    }

    [Fact]
    public async Task ChoicesAsync_Always_GivesUpOnTheProgramAfterTenSeconds()
    {
        var machine = HealthyMachine();

        await ChoicesHarness(machine).ChoicesAsync("opencode");

        machine.Requests.ShouldHaveSingleItem().Timeout.ShouldBe(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task ChoicesAsync_Always_AsksTheProgramForItsModels()
    {
        var machine = HealthyMachine();

        await ChoicesHarness(machine).ChoicesAsync("opencode");

        machine.Requests
            .Any(request => request.FileName == OpencodePath && request.Arguments is ["models"])
            .ShouldBeTrue("opencode was not asked for its models");
    }

    [Fact]
    public async Task ChoicesAsync_Always_AsksTheProgramRunAsyncStarts()
    {
        using var home = new TempFolder("kn-opencode-");
        var run = new CapturedStreamingProcessRunner();
        var asked = HealthyMachine();
        var harness = new OpencodeHarness(
            run,
            asked,
            Options.Create(new OpencodeOptions { Executable = OpencodePath, HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });
        await harness.ChoicesAsync("opencode");

        asked.Requests.ShouldHaveSingleItem().FileName.ShouldBe(run.Launched!.FileName);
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

    private static PretendProcesses HealthyMachine() =>
        new PretendProcesses().Answers(OpencodePath, new ProcessResult(0, OpencodeOutput, ""));

    private static OpencodeHarness ChoicesHarness(
        PretendProcesses processes,
        string variant = "",
        string model = "anthropic/claude-sonnet-4-5") =>
        new(
            new CapturedStreamingProcessRunner(),
            processes,
            Options.Create(new OpencodeOptions { Executable = OpencodePath, Variant = variant, Model = model }),
            NullLogger<OpencodeHarness>.Instance);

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

    private static async Task Drain(IAgentHarness harness, AgentRunRequest request)
    {
        await foreach (var _ in harness.RunAsync(request))
        {
        }
    }
}
