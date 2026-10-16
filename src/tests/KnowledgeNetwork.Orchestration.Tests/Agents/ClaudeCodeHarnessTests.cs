using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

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

        Assert.True(at >= 0, "the command line did not carry a model");
        Assert.Equal("overridden", arguments[at + 1]);
        Assert.DoesNotContain("configured", arguments);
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

        Assert.True(at >= 0, "the command line did not carry a model");
        Assert.Equal("configured", arguments[at + 1]);
    }

    private static async Task Drain(IAgentHarness harness, AgentRunRequest request)
    {
        await foreach (var _ in harness.RunAsync(request))
        {
        }
    }
}
