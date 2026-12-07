using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

/// <summary>The real registry and both real harnesses: every name it carries answers for both jobs.</summary>
public sealed class AgentHarnessRegistryTests
{
    private const string OpencodePath = "/pretend/opencode";

    private static readonly AgentHarnessRegistry All =
        NewRegistry(new CapturedStreamingProcessRunner(), HealthyProcesses());

    public static TheoryData<string> Names
    {
        get
        {
            var names = new TheoryData<string>();

            foreach (var name in All.Names)
            {
                names.Add(name);
            }

            return names;
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task Get_EachAgent_PassesTheRequestedEffortToItsProgram(string name)
    {
        using var home = new TempFolder("kn-agent-");
        var process = new CapturedStreamingProcessRunner();
        var registry = NewRegistry(process, HealthyProcesses(), home: home.Path);

        await Drain(registry.Get(name), new AgentRunRequest
        {
            WorkingDirectory = home.Path,
            Prompt = "hello",
            Effort = "max",
        });

        // opencode 2 takes it after the model's name, as model#max; Claude Code takes it alone.
        var reached = name == "opencode"
            ? process.Launched!.Arguments.Any(argument => argument.EndsWith("#max"))
            : process.Launched!.Arguments.Contains("max");

        reached.ShouldBeTrue($"the effort did not reach {name}'s command line");
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task ChoicesOf_EachAgent_OffersItsConfiguredEffortAsTheDefault(string name)
    {
        var registry = NewRegistry(new CapturedStreamingProcessRunner(), HealthyProcesses());

        var entry = await registry.ChoicesOf(name).ChoicesAsync(name);

        entry.Efforts.ShouldContain("high");
        entry.DefaultEffort.ShouldBe("high");
    }

    [Fact]
    public void ChoicesOf_UnknownName_Throws()
    {
        var registry = NewRegistry(new CapturedStreamingProcessRunner(), HealthyProcesses());

        Should.Throw<ArgumentException>(() => registry.ChoicesOf("codex"));
    }

    private static AgentHarnessRegistry NewRegistry(
        CapturedStreamingProcessRunner run,
        PretendProcesses collect,
        string effort = "high",
        string home = "") =>
        new(
            new ClaudeCodeHarness(
                run,
                collect,
                Options.Create(new AgentOptions { Effort = effort }),
                NullLogger<ClaudeCodeHarness>.Instance),
            new OpencodeHarness(
                run,
                collect,
                Options.Create(new OpencodeOptions
                {
                    Executable = OpencodePath,
                    Variant = effort,
                    HomeFolder = home,
                }),
                NullLogger<OpencodeHarness>.Instance));

    private static PretendProcesses HealthyProcesses() =>
        new PretendProcesses()
            .Answers("claude", new ProcessResult(0, "2.1.269 (Claude Code)", ""))
            .Answers(OpencodePath, new ProcessResult(0, "opencode/big-pickle\n", ""));

    private static async Task Drain(IAgentHarness harness, AgentRunRequest request)
    {
        await foreach (var _ in harness.RunAsync(request))
        {
        }
    }
}
