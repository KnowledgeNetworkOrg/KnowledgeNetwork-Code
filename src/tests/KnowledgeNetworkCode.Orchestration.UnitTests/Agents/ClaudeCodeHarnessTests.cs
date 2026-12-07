using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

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
    public async Task RunAsync_CompactionPointSet_PutsAutocompactOnTheCommandLine()
    {
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance,
            new FixedOptions<HarnessOptions>(
                new HarnessOptions { CompactAt = { ["claude"] = 200_000 } }));

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--autocompact");

        at.ShouldBeGreaterThanOrEqualTo(0, "the command line did not carry a compaction point");
        arguments[at + 1].ShouldBe("200000");
    }

    [Fact]
    public async Task RunAsync_RequestNamesACompactionPoint_BeatsTheHarnessSetting()
    {
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance,
            new FixedOptions<HarnessOptions>(
                new HarnessOptions { CompactAt = { ["claude"] = 200_000 } }));

        await Drain(
            harness,
            new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello", CompactAt = 400_000 });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--autocompact");

        at.ShouldBeGreaterThanOrEqualTo(0, "the command line did not carry a compaction point");
        arguments[at + 1].ShouldBe("400000");
    }

    [Fact]
    public async Task RunAsync_RequestNamesAutoAndTheHarnessHasAPoint_PassesAuto()
    {
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance,
            new FixedOptions<HarnessOptions>(
                new HarnessOptions { CompactAt = { ["claude"] = 200_000 } }));

        await Drain(
            harness,
            new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello", CompactAt = 0 });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--autocompact");

        at.ShouldBeGreaterThanOrEqualTo(0, "the command line did not carry a compaction point");
        arguments[at + 1].ShouldBe("auto");
    }

    [Fact]
    public async Task RunAsync_RequestPointBelowTheRange_ClampsIt()
    {
        // A point a stored run holds is clamped like a hand-edited setting, so one bad number never
        // reaches Claude Code as a flag it refuses.
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(
            harness,
            new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello", CompactAt = 50_000 });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--autocompact");

        at.ShouldBeGreaterThanOrEqualTo(0, "the command line did not carry a compaction point");
        arguments[at + 1].ShouldBe("100000");
    }

    [Fact]
    public async Task RunAsync_NoCompactionPoint_PassesAuto()
    {
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--autocompact");

        at.ShouldBeGreaterThanOrEqualTo(0, "the command line did not carry a compaction point");
        arguments[at + 1].ShouldBe("auto");
    }

    [Fact]
    public async Task ChoicesAsync_ListingPrintsNothing_OffersTheFourAliases()
    {
        var log = new RecordingLogger<ClaudeCodeHarness>();

        var entry = await Harness(HealthyMachine(), logger: log).ChoicesAsync("claude");

        entry.Available.ShouldBeTrue();
        entry.UnavailableReason.ShouldBeNull();
        entry.Models.ShouldBe(["fable", "opus", "sonnet", "haiku"]);
        entry.ModelDetails.ShouldBeEmpty();
        entry.DefaultModel.ShouldBe("sonnet");
        entry.Efforts.ShouldBe(["low", "medium", "high", "xhigh", "max"]);
        entry.DefaultEffort.ShouldBe("xhigh");
        AssertFallbackWarning(log, "printed no control_response line");
    }

    [Fact]
    public async Task ChoicesAsync_ListingPrintsNothingAndConfiguredAlias_DoesNotRepeatIt()
    {
        var log = new RecordingLogger<ClaudeCodeHarness>();

        var entry = await Harness(HealthyMachine(), model: "opus", logger: log).ChoicesAsync("claude");

        entry.Models.ShouldBe(["fable", "opus", "sonnet", "haiku"]);
        entry.DefaultModel.ShouldBe("opus");
        AssertFallbackWarning(log, "printed no control_response line");
    }

    [Fact]
    public async Task ChoicesAsync_ListingPrintsNothingAndConfiguredFullName_AddsItAndMarksItDefault()
    {
        // A full model name is not in the fallback, but it is what the person configured, and the
        // list never second-guesses that.
        var log = new RecordingLogger<ClaudeCodeHarness>();

        var entry = await Harness(HealthyMachine(), model: "claude-sonnet-5", logger: log)
            .ChoicesAsync("claude");

        entry.Models.ShouldBe(["fable", "opus", "sonnet", "haiku", "claude-sonnet-5"]);
        entry.ModelDetails.ShouldBeEmpty();
        entry.DefaultModel.ShouldBe("claude-sonnet-5");
        AssertFallbackWarning(log, "printed no control_response line");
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
    public async Task ChoicesAsync_ClaudeCodeVersionFails_ListedUnavailableAndStartsNoListing()
    {
        var streamed = new CapturedStreamingProcessRunner();
        var machine = HealthyMachine()
            .Answers("claude", new ProcessResult(1, "", "Something went wrong.\n"));
        var harness = new ClaudeCodeHarness(
            streamed,
            machine,
            Options.Create(new AgentOptions { Model = "sonnet", Effort = "xhigh" }),
            NullLogger<ClaudeCodeHarness>.Instance);

        var entry = await harness.ChoicesAsync("claude");

        AssertUnavailable(entry, expectedDefault: "sonnet");
        machine.Requests.ShouldHaveSingleItem();
        streamed.Launched.ShouldBeNull();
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
        var launched = run.Launched!;

        await harness.ChoicesAsync("claude");

        asked.Requests.ShouldHaveSingleItem().FileName.ShouldBe(launched.FileName);
    }

    [Fact]
    public async Task ChoicesAsync_GoodListing_OffersTheListedValuesWithDetails()
    {
        var harness = Harness(
            HealthyMachine(),
            runner: Scripted(Listing("opus", "claude-opus-4-6", "sonnet")));

        var entry = await harness.ChoicesAsync("claude");

        entry.Models.ShouldBe(["opus", "claude-opus-4-6", "sonnet"]);
        entry.ModelDetails.Select(model => model.Value).ShouldBe(["opus", "claude-opus-4-6", "sonnet"]);
        entry.ModelDetails[1].DisplayName.ShouldBe("claude-opus-4-6 display");
        entry.ModelDetails[1].Description.ShouldBe("claude-opus-4-6 description");
        entry.ModelDetails[1].ResolvedModel.ShouldBe("claude-opus-4-6 resolved");
    }

    [Fact]
    public async Task ChoicesAsync_GoodListingAndConfiguredModelNotListed_AddsItWithoutDetails()
    {
        var harness = Harness(
            HealthyMachine(),
            model: "claude-configured-9",
            runner: Scripted(Listing("opus", "sonnet")));

        var entry = await harness.ChoicesAsync("claude");

        entry.Models.ShouldBe(["opus", "sonnet", "claude-configured-9"]);
        entry.ModelDetails.Select(model => model.Value).ShouldBe(["opus", "sonnet"]);
        entry.DefaultModel.ShouldBe("claude-configured-9");
    }

    [Fact]
    public async Task ChoicesAsync_Listing_StartsClaudeWithTheRunsIsolationInTheTemporaryFolder()
    {
        var run = new CapturedStreamingProcessRunner();
        var runHarness = new ClaudeCodeHarness(
            run,
            HealthyMachine(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(runHarness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var listing = new CapturedStreamingProcessRunner();
        var listingHarness = new ClaudeCodeHarness(
            listing,
            HealthyMachine(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await listingHarness.ChoicesAsync("claude");

        var request = listing.Launched!;

        request.FileName.ShouldBe("claude");
        request.Arguments.ShouldBe(
        [
            "-p",
            "--input-format", "stream-json",
            "--output-format", "stream-json",
            "--verbose",
            .. IsolationArguments(run.Launched!),
        ]);
        request.StandardInput.ShouldBe(
            """{"type":"control_request","request_id":"kncode-models","request":{"subtype":"initialize"}}""" + "\n");
        request.Timeout.ShouldBe(TimeSpan.FromSeconds(10));
        request.WorkingDirectory.ShouldBe(Path.GetTempPath());
    }

    [Fact]
    public async Task ChoicesAsync_ListingExitsNonZero_OffersTheFourAliases()
    {
        // A good listing is printed first, so only the way the program ended can make this a fallback.
        var log = new RecordingLogger<ClaudeCodeHarness>();
        var runner = new ScriptedStreamingProcessRunner(
            new ProcessOutputLine(Listing("opus")),
            Ended(1));

        var entry = await Harness(HealthyMachine(), runner: runner, logger: log).ChoicesAsync("claude");

        AssertFallback(entry);
        AssertFallbackWarning(log, "exited with code 1");
    }

    [Fact]
    public async Task ChoicesAsync_ListingTimesOut_OffersTheFourAliases()
    {
        // A good listing is printed first, so only the way the program ended can make this a fallback.
        var log = new RecordingLogger<ClaudeCodeHarness>();
        var runner = new ScriptedStreamingProcessRunner(
            new ProcessOutputLine(Listing("opus")),
            new ProcessEnded(ProcessOutcome.TimedOut, null, "", TimeSpan.Zero));

        var entry = await Harness(HealthyMachine(), runner: runner, logger: log).ChoicesAsync("claude");

        AssertFallback(entry);
        AssertFallbackWarning(log, "did not finish in time");
    }

    [Fact]
    public async Task ChoicesAsync_ListingCannotBeStarted_OffersTheFourAliases()
    {
        var log = new RecordingLogger<ClaudeCodeHarness>();
        var runner = Substitute.For<IStreamingProcessRunner>();
        runner.StreamAsync(default!, default)
            .ReturnsForAnyArgs(_ => Failing(new ProcessRunException("Could not start 'claude'.")));

        var entry = await Harness(HealthyMachine(), runner: runner, logger: log).ChoicesAsync("claude");

        AssertFallback(entry);
        AssertFallbackWarning(log, "could not be started");
    }

    [Fact]
    public async Task ChoicesAsync_ListingIsCancelled_LetsTheCancellationThrough()
    {
        var runner = Substitute.For<IStreamingProcessRunner>();
        runner.StreamAsync(default!, default)
            .ReturnsForAnyArgs(_ => Failing(new OperationCanceledException()));

        await Should.ThrowAsync<OperationCanceledException>(
            () => Harness(HealthyMachine(), runner: runner).ChoicesAsync("claude"));
    }

    [Fact]
    public async Task ChoicesAsync_ListingLineUnusable_OffersTheFourAliases()
    {
        var log = new RecordingLogger<ClaudeCodeHarness>();
        var unusable =
            """{"type":"control_response","response":{"subtype":"success","request_id":"kncode-models","response":{"models":[],"account":"person-secret"}}}""";

        var entry = await Harness(HealthyMachine(), runner: Scripted(unusable), logger: log)
            .ChoicesAsync("claude");

        AssertFallback(entry);
        AssertFallbackWarning(log, "carried no usable models", answerText: "person-secret");
    }

    [Fact]
    public async Task ChoicesAsync_GoodListing_AsksOnceForItAndChecksTheVersionEachTime()
    {
        var machine = HealthyMachine();
        var runner = Playing(new ProcessOutputLine(Listing("opus", "sonnet")), Ended(0));
        var harness = new ClaudeCodeHarness(
            runner,
            machine,
            Options.Create(new AgentOptions { Model = "sonnet", Effort = "xhigh" }),
            NullLogger<ClaudeCodeHarness>.Instance);

        var first = await harness.ChoicesAsync("claude");
        var second = await harness.ChoicesAsync("claude");

        runner.ReceivedWithAnyArgs(1).StreamAsync(default!, default);
        machine.Requests.Count.ShouldBe(2);
        second.Models.ShouldBe(first.Models);
        second.ModelDetails.ShouldBe(first.ModelDetails);
    }

    [Fact]
    public async Task ChoicesAsync_Fallback_AsksAgainOnTheNextCall()
    {
        var runner = Playing();
        var harness = new ClaudeCodeHarness(
            runner,
            HealthyMachine(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await harness.ChoicesAsync("claude");
        await harness.ChoicesAsync("claude");

        runner.ReceivedWithAnyArgs(2).StreamAsync(default!, default);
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
    public async Task RunAsync_ResumeSessionGiven_ContinuesThatSessionWithTheSameLaunch()
    {
        // The one extra ask for a missing answer continues the first run's session, and everything
        // else about the launch is the first run's: the buttons address and the isolation flags.
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        var first = new AgentRunRequest
        {
            WorkingDirectory = ".",
            Prompt = "hello",
            ButtonsAddress = "http://127.0.0.1:5000/buttons/abc/mcp",
        };

        await Drain(harness, first);

        var firstArguments = process.Launched!.Arguments.ToList();

        await Drain(harness, first with { ResumeSessionId = "abc-123", Prompt = "press it" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--resume");

        at.ShouldBeGreaterThanOrEqualTo(0, "--resume was not passed");
        arguments[at + 1].ShouldBe("abc-123");
        arguments.Where(argument => argument != "--resume" && argument != "abc-123").ShouldBe(firstArguments);
        process.Launched.StandardInput.ShouldBe("press it");
    }

    [Fact]
    public async Task RunAsync_NoResumeSession_PassesNoResume()
    {
        var process = new CapturedStreamingProcessRunner();
        var harness = new ClaudeCodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        process.Launched!.Arguments.ShouldNotContain("--resume");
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

    private static PretendProcesses HealthyMachine() =>
        new PretendProcesses().Answers("claude", new ProcessResult(0, "2.1.269 (Claude Code)", ""));

    private static ClaudeCodeHarness Harness(
        PretendProcesses collect,
        string model = "sonnet",
        string effort = "xhigh",
        IStreamingProcessRunner? runner = null,
        ILogger<ClaudeCodeHarness>? logger = null) =>
        new(
            runner ?? new CapturedStreamingProcessRunner(),
            collect,
            Options.Create(new AgentOptions { Model = model, Effort = effort }),
            logger ?? NullLogger<ClaudeCodeHarness>.Instance);

    private static ScriptedStreamingProcessRunner Scripted(string? answer = null, int ended = 0)
    {
        ProcessEvent[] events = answer is null
            ? [Ended(ended)]
            : [new ProcessOutputLine(answer), Ended(ended)];

        return new ScriptedStreamingProcessRunner(events);
    }

    private static ProcessEnded Ended(int exitCode) =>
        new(ProcessOutcome.Exited, exitCode, "", TimeSpan.Zero);

    private static string Listing(params string[] values) =>
        """{"type":"control_response","response":{"subtype":"success","request_id":"kncode-models","response":{"models":["""
        + string.Join(",", values.Select(Model))
        + "]}}}";

    private static string Model(string value) =>
        $$"""{"value":"{{value}}","displayName":"{{value}} display","description":"{{value}} description","resolvedModel":"{{value}} resolved"}""";

    private static IEnumerable<string> IsolationArguments(StreamingProcessRequest request)
    {
        var arguments = request.Arguments.ToList();
        var at = arguments.IndexOf("--disable-slash-commands");

        at.ShouldBeGreaterThanOrEqualTo(0, "the isolation flags were not passed");

        // Six items: two flags that stand alone and two that each carry a value.
        return arguments.Skip(at).Take(6);
    }

    private static void AssertFallback(AgentEntry entry)
    {
        entry.Models.ShouldBe(["fable", "opus", "sonnet", "haiku"]);
        entry.ModelDetails.ShouldBeEmpty();
    }

    private static void AssertFallbackWarning(
        RecordingLogger<ClaudeCodeHarness> log, string reason, string? answerText = null)
    {
        var warning = log.Entries.ShouldHaveSingleItem();

        warning.Level.ShouldBe(LogLevel.Warning);
        warning.Message.ShouldContain(reason, Case.Sensitive);

        if (answerText is not null)
        {
            warning.Message.ShouldNotContain(answerText, Case.Sensitive);
        }
    }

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

    private static async Task Drain(IAgentHarness harness, AgentRunRequest request)
    {
        await foreach (var _ in harness.RunAsync(request))
        {
        }
    }

    /// <summary>Plays the same script on every launch, and lets a test count the launches.</summary>
    private static IStreamingProcessRunner Playing(params ProcessEvent[] events)
    {
        var runner = Substitute.For<IStreamingProcessRunner>();

        runner.StreamAsync(default!, default)
            .ReturnsForAnyArgs(_ => new ScriptedStreamingProcessRunner(events).StreamAsync(default!, default));

        return runner;
    }

    /// <summary>A stream that fails as soon as it is read, as a program that cannot be started does.</summary>
    private static async IAsyncEnumerable<ProcessEvent> Failing(Exception failure)
    {
        await Task.CompletedTask;

        // Only so the compiler still sees a reachable yield, which keeps this an async iterator that
        // fails on the first read rather than when it is called.
        if (failure is not null)
        {
            throw failure;
        }

        yield break;
    }
}
