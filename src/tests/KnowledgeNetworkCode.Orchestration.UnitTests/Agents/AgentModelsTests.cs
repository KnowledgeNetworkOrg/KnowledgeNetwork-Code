using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

/// <summary>
/// The list of agents and their models that the board offers a person choosing what to run.
/// </summary>
/// <remarks>
/// Worth testing because the board takes this list at its word: a model listed here that the agent
/// cannot run is a run that fails after it was started, and an agent that cannot be reached must
/// still come back as an answer, not as an error that hides the other agent.
/// </remarks>
public sealed class AgentModelsTests
{
    /// <summary>
    /// A full path, which <see cref="OpencodeExecutable.Resolve"/> returns as given, so no test
    /// depends on what is on the PATH of the machine running it.
    /// </summary>
    private const string OpencodePath = "/pretend/opencode";

    [Fact]
    public async Task ListAsync_OneAgentUnavailable_OtherIsStillListed()
    {
        var machine = HealthyMachine().CannotStart(OpencodePath);

        var entries = await Build(machine).ListAsync();

        Named(entries, "claude").Available.ShouldBeTrue();
        Named(entries, "opencode").Available.ShouldBeFalse();
    }

    [Fact]
    public async Task ListAsync_Always_ListsAgentsInRegistryOrder()
    {
        var entries = await Build(HealthyMachine()).ListAsync();

        entries.Select(entry => entry.Name).ShouldBe(["claude", "opencode"]);
    }

    [Fact]
    public async Task ListAsync_RegistryHasOnlyClaude_DoesNotAskOpencode()
    {
        var machine = HealthyMachine();
        var models = new AgentModels(new TestAgentRegistry(Claude(machine)));

        var entries = await models.ListAsync();

        entries.ShouldHaveSingleItem().Name.ShouldBe("claude");
        machine.Requests.ShouldNotContain(request => request.FileName == OpencodePath);
    }

    private static PretendProcesses HealthyMachine() =>
        new PretendProcesses()
            .Answers("claude", new ProcessResult(0, "2.1.269 (Claude Code)", ""))
            .Answers(OpencodePath, new ProcessResult(0, "opencode/big-pickle\n", ""));

    private static AgentModels Build(PretendProcesses processes) =>
        new(new AgentHarnessRegistry(Claude(processes), Opencode(processes)));

    private static ClaudeCodeHarness Claude(PretendProcesses processes) =>
        new(
            new CapturedStreamingProcessRunner(),
            processes,
            Options.Create(new AgentOptions()),
            NullLogger<ClaudeCodeHarness>.Instance);

    private static OpencodeHarness Opencode(PretendProcesses processes) =>
        new(
            new CapturedStreamingProcessRunner(),
            processes,
            Options.Create(new OpencodeOptions { Executable = OpencodePath }),
            NullLogger<OpencodeHarness>.Instance);

    private static AgentEntry Named(IReadOnlyList<AgentEntry> entries, string name) =>
        entries.Where(entry => entry.Name == name).ShouldHaveSingleItem();
}
