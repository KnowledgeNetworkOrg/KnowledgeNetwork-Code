using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Agents;

/// <summary>What the Claude Code harness puts on the command line.</summary>
public sealed class ClaudeCodeHarnessTests
{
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
