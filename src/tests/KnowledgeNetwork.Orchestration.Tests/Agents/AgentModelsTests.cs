using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Agents;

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
    private const string Opencode = "/pretend/opencode";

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
    public async Task ListAsync_ClaudeCodeAvailable_OffersTheFourAliases()
    {
        var entries = await Build(HealthyMachine()).ListAsync();

        var entry = Named(entries, "claude");

        entry.Available.ShouldBeTrue();
        entry.UnavailableReason.ShouldBeNull();
        entry.Models.ShouldBe(["fable", "opus", "sonnet", "haiku"]);
        entry.DefaultModel.ShouldBe("sonnet");
        entry.Efforts.ShouldBe(["low", "medium", "high", "xhigh", "max"]);
        entry.DefaultEffort.ShouldBe("xhigh");
    }

    [Fact]
    public async Task ListAsync_ClaudeCodeConfiguredAlias_DoesNotRepeatIt()
    {
        var entries = await Build(HealthyMachine(), claudeModel: "opus").ListAsync();

        var entry = Named(entries, "claude");

        entry.Models.ShouldBe(["fable", "opus", "sonnet", "haiku"]);
        entry.DefaultModel.ShouldBe("opus");
    }

    [Fact]
    public async Task ListAsync_ClaudeCodeConfiguredFullName_AddsItAndMarksItDefault()
    {
        // A full model name is not an alias, but it is what the person configured, and the list
        // never second-guesses that.
        var entries = await Build(HealthyMachine(), claudeModel: "claude-sonnet-5").ListAsync();

        var entry = Named(entries, "claude");

        entry.Models.ShouldBe(["fable", "opus", "sonnet", "haiku", "claude-sonnet-5"]);
        entry.DefaultModel.ShouldBe("claude-sonnet-5");
    }

    [Fact]
    public async Task ListAsync_ClaudeCodeConfiguredEffortNotListed_AddsItAndMarksItDefault()
    {
        // The board sends its preselected effort as a choice, so a configured effort missing from
        // the list would refuse every start from the board.
        var entries = await Build(HealthyMachine(), claudeEffort: "ultra").ListAsync();

        var entry = Named(entries, "claude");

        entry.Efforts.ShouldBe(["low", "medium", "high", "xhigh", "max", "ultra"]);
        entry.DefaultEffort.ShouldBe("ultra");
    }

    [Fact]
    public async Task ListAsync_ClaudeCodeVersionFails_ListedUnavailable()
    {
        var machine = HealthyMachine()
            .Answers("claude", new ProcessResult(1, "", "Something went wrong.\n"));

        var entries = await Build(machine).ListAsync();

        AssertUnavailable(Named(entries, "claude"), expectedDefault: "sonnet");
    }

    [Fact]
    public async Task ListAsync_ClaudeCodeCannotStart_ListedUnavailable()
    {
        var machine = HealthyMachine().CannotStart("claude");

        var entries = await Build(machine).ListAsync();

        AssertUnavailable(Named(entries, "claude"), expectedDefault: "sonnet");
    }

    [Fact]
    public async Task ListAsync_OpencodeOutput_ListsEveryNonBlankLineAsAModel()
    {
        var entries = await Build(HealthyMachine()).ListAsync();

        var entry = Named(entries, "opencode");

        entry.Available.ShouldBeTrue();
        entry.UnavailableReason.ShouldBeNull();
        entry.Models.ShouldBe(["opencode/big-pickle", "anthropic/claude-sonnet-4-5", "openai/gpt-5"]);
        entry.DefaultModel.ShouldBe("anthropic/claude-sonnet-4-5");
        entry.Efforts.ShouldBeEmpty();
        entry.DefaultEffort.ShouldBeEmpty();
    }

    [Fact]
    public async Task ListAsync_OpencodeConfiguredModelNotPrinted_AddsItAndMarksItDefault()
    {
        var entries = await Build(HealthyMachine(), opencodeModel: "local/custom-model").ListAsync();

        var entry = Named(entries, "opencode");

        entry.Models.ShouldBe(
            ["opencode/big-pickle", "anthropic/claude-sonnet-4-5", "openai/gpt-5", "local/custom-model"]);
        entry.DefaultModel.ShouldBe("local/custom-model");
    }

    [Fact]
    public async Task ListAsync_OpencodeCannotStart_ListedUnavailable()
    {
        var machine = HealthyMachine().CannotStart(Opencode);

        var entries = await Build(machine).ListAsync();

        AssertUnavailable(Named(entries, "opencode"), expectedDefault: "anthropic/claude-sonnet-4-5");
    }

    [Fact]
    public async Task ListAsync_OpencodeExitsWithError_ListedUnavailableWithItsComplaint()
    {
        var machine = HealthyMachine()
            .Answers(Opencode, new ProcessResult(1, "", "No providers are configured.\n"));

        var entries = await Build(machine).ListAsync();

        var entry = Named(entries, "opencode");

        AssertUnavailable(entry, expectedDefault: "anthropic/claude-sonnet-4-5");

        // The exit code alone would send a person to a terminal to find out what it meant.
        var reason = entry.UnavailableReason.ShouldNotBeNull();

        reason.ShouldContain("code 1", Case.Sensitive);
        reason.ShouldContain("No providers are configured.", Case.Sensitive);
    }

    [Fact]
    public async Task ListAsync_OpencodePrintsNothing_ListedUnavailable()
    {
        var machine = HealthyMachine()
            .Answers(Opencode, new ProcessResult(0, "\r\n  \r\n", ""));

        var entries = await Build(machine).ListAsync();

        AssertUnavailable(Named(entries, "opencode"), expectedDefault: "anthropic/claude-sonnet-4-5");
    }

    [Fact]
    public async Task ListAsync_OneAgentUnavailable_OtherIsStillListed()
    {
        var machine = HealthyMachine().CannotStart(Opencode);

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
        var models = new AgentModels(
            new TestAgentRegistry(ScriptedAgent.Saying("claude")),
            machine,
            Options.Create(new AgentOptions()),
            Options.Create(new OpencodeOptions { Executable = Opencode }));

        var entries = await models.ListAsync();

        entries.ShouldHaveSingleItem().Name.ShouldBe("claude");
        machine.Requests.ShouldNotContain(request => request.FileName == Opencode);
    }

    [Fact]
    public async Task ListAsync_AgentWithNoListingRule_ListedUnavailable()
    {
        var models = new AgentModels(
            new RegistryOf("mystery"),
            HealthyMachine(),
            Options.Create(new AgentOptions()),
            Options.Create(new OpencodeOptions { Executable = Opencode }));

        var entries = await models.ListAsync();

        var entry = entries.ShouldHaveSingleItem();

        entry.Name.ShouldBe("mystery");
        entry.Available.ShouldBeFalse();
        entry.UnavailableReason.ShouldNotBeNullOrWhiteSpace();
        entry.Models.ShouldBeEmpty();
    }

    [Fact]
    public async Task ListAsync_Always_GivesUpOnEachProgramAfterTenSeconds()
    {
        var machine = HealthyMachine();

        await Build(machine).ListAsync();

        machine.Requests.Count.ShouldBe(2);
        foreach (var request in machine.Requests)
        {
            request.Timeout.ShouldBe(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task ListAsync_Always_AsksClaudeCodeForItsVersionAndOpencodeForItsModels()
    {
        var machine = HealthyMachine();

        await Build(machine).ListAsync();

        machine.Requests
            .Any(request => request.FileName == "claude" && request.Arguments is ["--version"])
            .ShouldBeTrue("claude was not asked for its version");
        machine.Requests
            .Any(request => request.FileName == Opencode && request.Arguments is ["models"])
            .ShouldBeTrue("opencode was not asked for its models");
    }

    private static PretendProcesses HealthyMachine() =>
        new PretendProcesses()
            .Answers("claude", new ProcessResult(0, "2.1.269 (Claude Code)", ""))
            .Answers(Opencode, new ProcessResult(0, OpencodeOutput, ""));

    private static AgentModels Build(
        PretendProcesses processes,
        string claudeModel = "sonnet",
        string opencodeModel = "anthropic/claude-sonnet-4-5",
        string claudeEffort = "xhigh") =>
        new(
            new TestAgentRegistry(ScriptedAgent.Saying("claude"), ScriptedAgent.Saying("opencode")),
            processes,
            Options.Create(new AgentOptions { Model = claudeModel, Effort = claudeEffort }),
            Options.Create(new OpencodeOptions { Executable = Opencode, Model = opencodeModel }));

    private static AgentEntry Named(IReadOnlyList<AgentEntry> entries, string name) =>
        entries.Where(entry => entry.Name == name).ShouldHaveSingleItem();

    /// <summary>
    /// Nothing can be run, so nothing is offered — but the entry still says what it would have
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

    /// <summary>A registry of names the service has no rule for. It is only ever asked for its names.</summary>
    private sealed class RegistryOf(params string[] names) : IAgentHarnessRegistry
    {
        public IReadOnlyList<string> Names => names;

        public bool Supports(string name) => names.Contains(name);

        public IAgentHarness Get(string name) => throw new NotSupportedException();
    }
}
