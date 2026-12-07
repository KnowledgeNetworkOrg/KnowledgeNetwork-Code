using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Processes;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Agents;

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

        listener.Refusals.ShouldBeEmpty(
            $"the listener refused the agent's request: {string.Join("; ", listener.Refusals)}");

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

        // opencode 2 hands the agent a repository's AGENTS.md, not its CLAUDE.md.
        File.WriteAllText(
            Path.Combine(workspace.Path, "AGENTS.md"),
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
            // Told not to use tools, or the agent goes looking for instruction files and reads the
            // person's by choice, which no setting of this tool can stop; what was handed over is
            // what is under test.
            Prompt = ClaudeCodeHarnessTests.InstructionHeadingsPrompt + " Do not use any tools.",
            Timeout = TimeSpan.FromMinutes(5),
        });

        // As in ClaudeCodeHarnessTests: the person's own instructions open with that heading, so on
        // another person's machine it is absent either way.
        answer.ShouldContain("Stand-in Repository Rules", customMessage: $"the agent answered: {answer}");
        answer.ShouldNotContain("Personal Agent Defaults", customMessage: $"the agent answered: {answer}");

        PersonSetupFiles.AssertUnchanged(before);
    }

    [NeedsOpencodeCliFact]
    public async Task RunAsync_RealOpencode_DoesNotSeeThePersonsSkills()
    {
        // opencode 2 reads the skills in the person's .agents folder and has no switch to stop it, so
        // the agent is denied the skill tool. On a machine with no such skills there is nothing to
        // see either way.
        using var home = new TempFolder("kn-opencode-");
        using var workspace = new TempFolder("kn-opencode-");

        var personal = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".agents", "skills");
        var names = Directory.Exists(personal)
            ? Directory.GetDirectories(personal).Select(Path.GetFileName).OfType<string>().ToList()
            : [];

        var harness = new OpencodeHarness(
            new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance),
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { HomeFolder = home.Path }),
            NullLogger<OpencodeHarness>.Instance);

        var answer = await AnswerAsync(harness, new AgentRunRequest
        {
            WorkingDirectory = workspace.Path,
            Prompt = "List the names of every skill available to you through your skill tool or your "
                + "skill list. Reply with the names only, comma separated, and nothing else. If you have "
                + "none, reply NONE.",
            Timeout = TimeSpan.FromMinutes(5),
        });

        // The positive check: a run that failed to start answers with its own error, and would
        // otherwise pass for having shown no skills.
        answer.ShouldContain("NONE", Case.Insensitive, $"the agent answered: {answer}");

        foreach (var name in names)
        {
            answer.ShouldNotContain(name, customMessage: $"the agent answered: {answer}");
        }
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
