using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Agents;

/// <summary>
/// The opencode harness: the configuration it hands over, and a real run against the CLI.
/// </summary>
public sealed class OpencodeHarnessTests
{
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
