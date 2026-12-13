using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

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
    public async Task RunAsync_CompactionPointSet_PutsItInTheConfiguration()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance,
            null,
            new FixedOptions<HarnessOptions>(
                new HarnessOptions { CompactAt = { ["opencode"] = 200_000 } }));

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var config = JsonNode.Parse(process.Launched!.Environment![OpencodeConfig.Variable])!;

        config["providers"]!["opencode-go"]!["models"]!["deepseek-v4.1-flash"]!["limit"]!["context"]!
            .GetValue<int>().ShouldBe(200_000);
        config["compaction"]!["auto"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task RunAsync_RequestNamesACompactionPoint_BeatsTheHarnessSetting()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance,
            null,
            new FixedOptions<HarnessOptions>(
                new HarnessOptions { CompactAt = { ["opencode"] = 200_000 } }));

        await Drain(
            harness,
            new AgentRunRequest
            {
                WorkingDirectory = ".",
                Prompt = "hello",
                Model = "opencode-go/deepseek-v4.1-flash",
                CompactAt = 400_000,
            });

        var config = JsonNode.Parse(process.Launched!.Environment![OpencodeConfig.Variable])!;

        config["providers"]!["opencode-go"]!["models"]!["deepseek-v4.1-flash"]!["limit"]!["context"]!
            .GetValue<int>().ShouldBe(400_000);
    }

    [Fact]
    public async Task RunAsync_RequestNamesAutoAndTheHarnessHasAPoint_WritesNoLimit()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance,
            null,
            new FixedOptions<HarnessOptions>(
                new HarnessOptions { CompactAt = { ["opencode"] = 200_000 } }));

        await Drain(
            harness,
            new AgentRunRequest
            {
                WorkingDirectory = ".",
                Prompt = "hello",
                Model = "opencode-go/deepseek-v4.1-flash",
                CompactAt = 0,
            });

        var config = JsonNode.Parse(process.Launched!.Environment![OpencodeConfig.Variable])!;

        config["providers"].ShouldBeNull();
        config["compaction"].ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_RequestPointAboveTheRange_ClampsIt()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance,
            null);

        await Drain(
            harness,
            new AgentRunRequest
            {
                WorkingDirectory = ".",
                Prompt = "hello",
                Model = "opencode-go/deepseek-v4.1-flash",
                CompactAt = 1_500_000,
            });

        var config = JsonNode.Parse(process.Launched!.Environment![OpencodeConfig.Variable])!;

        config["providers"]!["opencode-go"]!["models"]!["deepseek-v4.1-flash"]!["limit"]!["context"]!
            .GetValue<int>().ShouldBe(1_000_000);
    }

    [Fact]
    public async Task RunAsync_VariantConfigured_PassesItAndReportsItAsEffort()
    {
        // opencode's variant is its word for effort, so a configured one is both passed on the
        // command line, after the model's name as opencode 2 reads it, and reported, to be
        // recorded on the step.
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { Variant = "high", HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--model");

        at.ShouldBeGreaterThanOrEqualTo(0, "--model was not passed");
        arguments[at + 1].ShouldBe($"{new OpencodeOptions().Model}#high");
        arguments.ShouldNotContain("--variant");
        ((IAgentHarness)harness).Effort.ShouldBe("high");
    }

    [Fact]
    public async Task RunAsync_RequestNamesAModelAndAnEffort_PutsTheEffortOnThatModel()
    {
        // The variant belongs to the model the step runs, not to the configured one.
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(
            harness,
            new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello", Model = "local/other", Effort = "max" });

        var arguments = process.Launched!.Arguments.ToList();

        arguments[arguments.IndexOf("--model") + 1].ShouldBe("local/other#max");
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

        // The model then comes from the configuration alone.
        process.Launched!.Arguments.ShouldNotContain("--model");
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
        var at = arguments.IndexOf("--model");

        at.ShouldBeGreaterThanOrEqualTo(0, "--model was not passed");
        arguments[at + 1].ShouldBe($"{new OpencodeOptions().Model}#max");
        arguments.ShouldNotContain($"{new OpencodeOptions().Model}#high");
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
            .Any(request => request.FileName == OpencodePath && request.Arguments is ["models", "--standalone"])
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
    public async Task RunAsync_Always_StartsInTheWorkingCopyAndNamesItInTheEnvironment()
    {
        // Starting the process in the folder is not enough: opencode follows an inherited PWD and
        // would edit whichever repository the tool was started from. opencode 2 has no --dir, so
        // the variable is the only way it is told.
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        var copy = Path.Combine(Path.GetTempPath(), "runs", "121-worktree");

        await Drain(harness, new AgentRunRequest { WorkingDirectory = copy, Prompt = "hello" });

        process.Launched!.Arguments.ShouldNotContain("--dir");
        process.Launched.WorkingDirectory.ShouldBe(copy);
        process.Launched.Environment!["PWD"].ShouldBe(copy);
    }

    [Fact]
    public async Task RunAsync_Always_RunsOnAServerOfItsOwn()
    {
        // Without it opencode 2 hands the work to a shared background service, which ignores the
        // environment this run hands over: the configuration home, the deny rules and the buttons.
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        process.Launched!.Arguments.ShouldContain("--standalone");
    }

    [Fact]
    public async Task RunAsync_Always_PointsTheConfigFolderAtTheToolsOwn()
    {
        // Without this opencode reads the person's global configuration and every run loads their
        // instructions, skills and MCP servers. The empty instruction file stands in for the
        // person's global one.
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
    public async Task RunAsync_ProcessExitsCleanlyAfterItsAnswer_FinishesTheRun()
    {
        // opencode 2 sends no closing record, so the harness has to ask its reader for one when the
        // process ends; without that every good run reads as one that stopped without finishing.
        using var home = new TempFolder("kn-opencode-");
        var harness = new OpencodeHarness(
            new ScriptedStreamingProcessRunner(
                new ProcessOutputLine("""{"type":"step_start","timestamp":1793075285000,"sessionID":"ses_a","part":{"type":"step-start"}}"""),
                new ProcessOutputLine("""{"type":"text","timestamp":1793075286000,"sessionID":"ses_a","part":{"type":"text","text":"done"}}"""),
                new ProcessEnded(ProcessOutcome.Exited, 0, "", TimeSpan.Zero)),
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        var events = new List<AgentEvent>();

        await foreach (var next in harness.RunAsync(new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" }))
        {
            events.Add(next);
        }

        var finished = events.OfType<AgentRunFinished>().ShouldHaveSingleItem();

        finished.Outcome.ShouldBe(AgentOutcome.Succeeded);
        finished.Text.ShouldBe("done");
    }

    [Fact]
    public async Task RunAsync_WokenAfterItsFirstStop_EndsWithTheLaterWords()
    {
        // The reader writes the later words only when the loop asks it to close after a finish went
        // by, so this needs both of them.
        using var home = new TempFolder("kn-opencode-");
        var harness = new OpencodeHarness(
            new ScriptedStreamingProcessRunner(
                new ProcessOutputLine("""{"type":"step_start","timestamp":1793075285000,"sessionID":"ses_a","part":{"type":"step-start"}}"""),
                new ProcessOutputLine("""{"type":"text","timestamp":1793075286000,"sessionID":"ses_a","part":{"type":"text","text":"waiting for the suites"}}"""),
                new ProcessOutputLine("""{"type":"step_finish","timestamp":1793075287000,"sessionID":"ses_a","part":{"type":"step-finish","reason":"stop"}}"""),
                new ProcessOutputLine("""{"type":"step_start","timestamp":1793075887000,"sessionID":"ses_a","part":{"type":"step-start"}}"""),
                new ProcessOutputLine("""{"type":"text","timestamp":1793075888000,"sessionID":"ses_a","part":{"type":"text","text":"all suites done"}}"""),
                new ProcessEnded(ProcessOutcome.Exited, 0, "", TimeSpan.Zero)),
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        var events = new List<AgentEvent>();

        await foreach (var next in harness.RunAsync(new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" }))
        {
            events.Add(next);
        }

        var finishes = events.OfType<AgentRunFinished>().ToList();

        finishes.Select(finished => finished.Text).ShouldBe(["waiting for the suites", "all suites done"]);
        events[^1].ShouldBe(finishes[1]);
    }

    [Fact]
    public async Task RunAsync_Always_TurnsOffClaudeCodesSkills()
    {
        // The configuration home alone does not stop Claude Code's skills loading, so they are
        // turned off by name. The other skills are denied in the configuration instead
        // (OpencodeConfigTests).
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

    [Fact]
    public async Task ChatAsync_NewSession_StartsOnAServerOfItsOwnAndNothingElse()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        await DrainChat(harness, Turn());

        process.Launched!.Arguments.ShouldBe(new[]
        {
            "run",
            "--standalone",
            "--format", "json",
            "--model", "opencode-go/deepseek-v4.1-flash",
        });
    }

    [Fact]
    public async Task ChatAsync_SessionGiven_ContinuesItWithTheSameLaunch()
    {
        using var home = new TempFolder("kn-opencode-");

        var first = new CapturedStreamingProcessRunner();
        await DrainChat(Harness(first, home), Turn());

        var second = new CapturedStreamingProcessRunner();
        await DrainChat(Harness(second, home), Turn(session: "ses_abc-1"));

        var withSession = second.Launched!.Arguments.ToList();
        var at = withSession.IndexOf("--session");

        at.ShouldBe(withSession.Count - 2);
        withSession[at + 1].ShouldBe("ses_abc-1");
        withSession.Take(at).ToList().ShouldBe(first.Launched!.Arguments.ToList());
    }

    [Fact]
    public async Task ChatAsync_EffortGiven_LeavesTheCommandLineAndConfigurationAsTheyWere()
    {
        using var home = new TempFolder("kn-opencode-");
        var without = new CapturedStreamingProcessRunner();

        await DrainChat(Harness(without, home), Turn());

        var process = new CapturedStreamingProcessRunner();

        await DrainChat(Harness(process, home), Turn(effort: "effort-probe"));

        process.Launched!.Arguments.ShouldBe(without.Launched!.Arguments);
        process.Launched.Environment!.Count.ShouldBe(without.Launched.Environment!.Count);

        foreach (var (key, value) in without.Launched.Environment!)
        {
            process.Launched.Environment[key].ShouldBe(value);
        }

        process.Launched.Arguments.ShouldAllBe(
            argument => !argument.Contains("effort-probe", StringComparison.Ordinal));
        process.Launched.Environment.Values.ShouldAllBe(
            value => !value.Contains("effort-probe", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChatAsync_Always_HandsOverTheChatConfigurationInTheVariable()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var turn = Turn();

        await DrainChat(Harness(process, home), turn);

        var config = JsonNode.Parse(process.Launched!.Environment![OpencodeConfig.Variable])!.AsObject();
        var servers = config["mcp"]!["servers"]!.AsObject();

        servers.Count.ShouldBe(1);
        servers["kncode"]!["url"]!.GetValue<string>().ShouldBe(turn.McpAddress);
        config["permissions"]!.AsArray().Count.ShouldBe(3);
        config.ContainsKey("agent").ShouldBeFalse();
    }

    [Fact]
    public async Task ChatAsync_Always_KeepsThePersonsSetupOut()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();

        await DrainChat(Harness(process, home), Turn());

        var environment = process.Launched!.Environment!;

        environment["XDG_CONFIG_HOME"].ShouldBe(Path.GetFullPath(home.Path));
        environment["OPENCODE_DISABLE_CLAUDE_CODE_SKILLS"].ShouldBe("1");

        var instructions = Path.Combine(home.Path, "opencode", "AGENTS.md");

        File.Exists(instructions).ShouldBeTrue("the tool's own instruction file was not created");
        File.ReadAllText(instructions).ShouldBeEmpty();
    }

    [Fact]
    public async Task ChatAsync_Always_RunsInTheFolderWithTheMessageOnStandardInput()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var turn = Turn();

        await DrainChat(Harness(process, home), turn);

        process.Launched!.WorkingDirectory.ShouldBe(turn.Folder);
        process.Launched.Environment!["PWD"].ShouldBe(turn.Folder);
        process.Launched.StandardInput.ShouldBe(turn.Message);
        process.Launched.Timeout.ShouldBe(turn.Timeout);
    }

    [Fact]
    public async Task ChatAsync_Always_PutsTheSecretOnlyInTheConfigurationVariable()
    {
        using var home = new TempFolder("kn-opencode-");
        var process = new CapturedStreamingProcessRunner();
        var secret = "knc_0123456789abcdef";
        var turn = Turn(secret: secret);

        await DrainChat(Harness(process, home), turn);

        var environment = process.Launched!.Environment!;

        environment[OpencodeConfig.Variable].ShouldContain(secret, Case.Sensitive);
        process.Launched.Arguments.ShouldAllBe(argument => !argument.Contains(secret, StringComparison.Ordinal));
        environment
            .Where(pair => pair.Key != OpencodeConfig.Variable)
            .ShouldAllBe(pair => !pair.Value.Contains(secret, StringComparison.Ordinal));
        process.Launched.StandardInput!.ShouldNotContain(secret, Case.Sensitive);
        Directory.EnumerateFiles(home.Path, "*", SearchOption.AllDirectories)
            .ShouldAllBe(path => !File.ReadAllText(path).Contains(secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChatAsync_RecordedFirstMessage_GivesTheReplyTheEndTheSpendingAndTheSession()
    {
        using var home = new TempFolder("kn-opencode-");
        var harness = Harness(Recording("chat-opencode-first.jsonl"), home);

        var events = await DrainChat(harness, Turn());

        var start = events.OfType<AgentRunStarted>().ShouldHaveSingleItem();

        start.Model.ShouldBe("opencode-go/deepseek-v4.1-flash");
        start.SessionId.ShouldBe("ses_d9ca32ee4ffeBp0dJ5IH60I3Gz");

        var sayings = events.OfType<AgentSaid>().ToList();

        sayings.Count.ShouldBe(2);
        sayings[^1].Text.ShouldStartWith("## Runs", Case.Sensitive);

        var end = events.OfType<AgentRunFinished>().ShouldHaveSingleItem();

        end.Outcome.ShouldBe(AgentOutcome.Succeeded);
        end.Turns.ShouldBe(3);
        end.Text.ShouldBe(sayings[^1].Text);
        end.SessionId.ShouldBe("ses_d9ca32ee4ffeBp0dJ5IH60I3Gz");
        end.Usage.ShouldNotBeNull();
        end.Usage!.InputTokens.ShouldBe(2778);
        end.Usage.OutputTokens.ShouldBe(622);
        end.Usage.CacheReadTokens.ShouldBe(4352);
        end.Usage.CacheWriteTokens.ShouldBe(0);
        end.Usage.ReasoningTokens.ShouldBe(269);
    }

    [Fact]
    public async Task ChatAsync_RecordedFollowUp_GivesTheReplyTheEndTheSpendingAndTheSession()
    {
        using var home = new TempFolder("kn-opencode-");
        var harness = Harness(Recording("chat-opencode-follow-up.jsonl"), home);

        var events = await DrainChat(harness, Turn(session: "ses_d9ca32ee4ffeBp0dJ5IH60I3Gz"));

        var start = events.OfType<AgentRunStarted>().ShouldHaveSingleItem();

        start.SessionId.ShouldBe("ses_d9ca32ee4ffeBp0dJ5IH60I3Gz");

        var said = events.OfType<AgentSaid>().ShouldHaveSingleItem();

        said.Text.ShouldStartWith("The board is quiet", Case.Sensitive);

        var end = events.OfType<AgentRunFinished>().ShouldHaveSingleItem();

        end.Outcome.ShouldBe(AgentOutcome.Succeeded);
        end.Turns.ShouldBe(1);
        end.Text.ShouldBe(said.Text);
        end.SessionId.ShouldBe("ses_d9ca32ee4ffeBp0dJ5IH60I3Gz");
        end.Usage.ShouldNotBeNull();
        end.Usage!.InputTokens.ShouldBe(729);
        end.Usage.OutputTokens.ShouldBe(70);
        end.Usage.CacheReadTokens.ShouldBe(3072);
        end.Usage.CacheWriteTokens.ShouldBe(0);
        end.Usage.ReasoningTokens.ShouldBe(36);
    }

    [Fact]
    public async Task ChatAsync_OutputCarriesTheSecret_LogsNothing()
    {
        // A chat's logger must see nothing: the engine above is the one place that logs, so the
        // secret is taken out in one place.
        using var home = new TempFolder("kn-opencode-");
        var secret = "knc_0123456789abcdef";
        var log = new RecordingLogger<OpencodeHarness>();
        var harness = new OpencodeHarness(
            new ScriptedStreamingProcessRunner(
                new ProcessOutputLine("not json, but " + secret),
                new ProcessErrorLine("failed with " + secret),
                new ProcessEnded(ProcessOutcome.Exited, 0, "", TimeSpan.Zero)),
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            log);

        await DrainChat(harness, Turn(secret: secret));

        log.Entries.ShouldBeEmpty();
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

    private static OpencodeHarness Harness(IStreamingProcessRunner runner, TempFolder home) =>
        new(
            runner,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

    private static async Task<List<AgentEvent>> DrainChat(OpencodeHarness harness, ChatTurn turn)
    {
        var events = new List<AgentEvent>();

        await foreach (var next in harness.ChatAsync(turn))
        {
            events.Add(next);
        }

        return events;
    }

    private static ChatTurn Turn(
        string? session = null,
        string model = "opencode-go/deepseek-v4.1-flash",
        string secret = "knc_secret",
        string? effort = null) =>
        new()
        {
            Folder = Path.Combine(Path.GetTempPath(), "chat"),
            Message = "hello",
            Model = model,
            McpAddress = "http://127.0.0.1:5000/mcp",
            Secret = secret,
            ResumeSessionId = session,
            Effort = effort,
            Timeout = ChatEngine.TimeLimit,
        };

    private static ScriptedStreamingProcessRunner Recording(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Recordings", name);
        var lines = File.ReadAllLines(path)
            .Where(line => line.Trim().Length > 0)
            .Select(line => (ProcessEvent)new ProcessOutputLine(line))
            .ToList();

        lines.Add(new ProcessEnded(ProcessOutcome.Exited, 0, "", TimeSpan.Zero));

        return new ScriptedStreamingProcessRunner([.. lines]);
    }

    private static async Task Drain(IAgentHarness harness, AgentRunRequest request)
    {
        await foreach (var _ in harness.RunAsync(request))
        {
        }
    }
}
