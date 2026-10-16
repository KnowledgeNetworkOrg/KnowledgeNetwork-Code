using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Options;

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

        Assert.True(entry.Available);
        Assert.Null(entry.UnavailableReason);
        Assert.Equal(["fable", "opus", "sonnet", "haiku"], entry.Models);
        Assert.Equal("sonnet", entry.DefaultModel);
    }

    [Fact]
    public async Task ListAsync_ClaudeCodeConfiguredAlias_DoesNotRepeatIt()
    {
        var entries = await Build(HealthyMachine(), claudeModel: "opus").ListAsync();

        var entry = Named(entries, "claude");

        Assert.Equal(["fable", "opus", "sonnet", "haiku"], entry.Models);
        Assert.Equal("opus", entry.DefaultModel);
    }

    [Fact]
    public async Task ListAsync_ClaudeCodeConfiguredFullName_AddsItAndMarksItDefault()
    {
        // A full model name is not an alias, but it is what the person configured, and the list
        // never second-guesses that.
        var entries = await Build(HealthyMachine(), claudeModel: "claude-sonnet-5").ListAsync();

        var entry = Named(entries, "claude");

        Assert.Equal(["fable", "opus", "sonnet", "haiku", "claude-sonnet-5"], entry.Models);
        Assert.Equal("claude-sonnet-5", entry.DefaultModel);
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

        Assert.True(entry.Available);
        Assert.Null(entry.UnavailableReason);
        Assert.Equal(["opencode/big-pickle", "anthropic/claude-sonnet-4-5", "openai/gpt-5"], entry.Models);
        Assert.Equal("anthropic/claude-sonnet-4-5", entry.DefaultModel);
    }

    [Fact]
    public async Task ListAsync_OpencodeConfiguredModelNotPrinted_AddsItAndMarksItDefault()
    {
        var entries = await Build(HealthyMachine(), opencodeModel: "local/custom-model").ListAsync();

        var entry = Named(entries, "opencode");

        Assert.Equal(
            ["opencode/big-pickle", "anthropic/claude-sonnet-4-5", "openai/gpt-5", "local/custom-model"],
            entry.Models);
        Assert.Equal("local/custom-model", entry.DefaultModel);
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
        Assert.Contains("code 1", entry.UnavailableReason);
        Assert.Contains("No providers are configured.", entry.UnavailableReason);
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

        Assert.True(Named(entries, "claude").Available);
        Assert.False(Named(entries, "opencode").Available);
    }

    [Fact]
    public async Task ListAsync_Always_ListsAgentsInRegistryOrder()
    {
        var entries = await Build(HealthyMachine()).ListAsync();

        Assert.Equal(["claude", "opencode"], entries.Select(entry => entry.Name));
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

        Assert.Equal("claude", Assert.Single(entries).Name);
        Assert.DoesNotContain(machine.Requests, request => request.FileName == Opencode);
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

        var entry = Assert.Single(entries);

        Assert.Equal("mystery", entry.Name);
        Assert.False(entry.Available);
        Assert.False(string.IsNullOrWhiteSpace(entry.UnavailableReason));
        Assert.Empty(entry.Models);
    }

    [Fact]
    public async Task ListAsync_Always_GivesUpOnEachProgramAfterTenSeconds()
    {
        var machine = HealthyMachine();

        await Build(machine).ListAsync();

        Assert.Equal(2, machine.Requests.Count);
        Assert.All(machine.Requests, request => Assert.Equal(TimeSpan.FromSeconds(10), request.Timeout));
    }

    [Fact]
    public async Task ListAsync_Always_AsksClaudeCodeForItsVersionAndOpencodeForItsModels()
    {
        var machine = HealthyMachine();

        await Build(machine).ListAsync();

        Assert.Contains(
            machine.Requests,
            request => request.FileName == "claude" && request.Arguments is ["--version"]);
        Assert.Contains(
            machine.Requests,
            request => request.FileName == Opencode && request.Arguments is ["models"]);
    }

    private static PretendProcesses HealthyMachine() =>
        new PretendProcesses()
            .Answers("claude", new ProcessResult(0, "2.1.269 (Claude Code)", ""))
            .Answers(Opencode, new ProcessResult(0, OpencodeOutput, ""));

    private static AgentModels Build(
        PretendProcesses processes,
        string claudeModel = "sonnet",
        string opencodeModel = "anthropic/claude-sonnet-4-5") =>
        new(
            new TestAgentRegistry(ScriptedAgent.Saying("claude"), ScriptedAgent.Saying("opencode")),
            processes,
            Options.Create(new AgentOptions { Model = claudeModel }),
            Options.Create(new OpencodeOptions { Executable = Opencode, Model = opencodeModel }));

    private static AgentEntry Named(IReadOnlyList<AgentEntry> entries, string name) =>
        Assert.Single(entries, entry => entry.Name == name);

    /// <summary>
    /// Nothing can be run, so nothing is offered — but the entry still says what it would have
    /// defaulted to, and says why in words rather than as an empty list.
    /// </summary>
    private static void AssertUnavailable(AgentEntry entry, string expectedDefault)
    {
        Assert.False(entry.Available);
        Assert.False(string.IsNullOrWhiteSpace(entry.UnavailableReason));
        Assert.Empty(entry.Models);
        Assert.Equal(expectedDefault, entry.DefaultModel);
    }

    /// <summary>A registry of names the service has no rule for. It is only ever asked for its names.</summary>
    private sealed class RegistryOf(params string[] names) : IAgentHarnessRegistry
    {
        public IReadOnlyList<string> Names => names;

        public bool Supports(string name) => names.Contains(name);

        public IAgentHarness Get(string name) => throw new NotSupportedException();
    }
}
