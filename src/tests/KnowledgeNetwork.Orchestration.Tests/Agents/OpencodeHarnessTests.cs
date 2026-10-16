using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Agents;

/// <summary>
/// The opencode harness: the configuration it hands over, and a real run against the CLI.
/// </summary>
public sealed class OpencodeHarnessTests
{
    [Fact]
    public async Task RunAsync_RequestNamesAModel_PutsItInTheConfiguration()
    {
        // opencode carries the model inside its config rather than in an argument, so the override
        // has to reach the config text or a step's model would be silently ignored.
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions()),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello", Model = "overridden" });

        var config = process.Launched!.Environment![OpencodeConfig.Variable];

        config.ShouldContain("\"model\":\"overridden\"", Case.Sensitive);
        config.ShouldNotContain(new OpencodeOptions().Model, Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_RequestNamesNoModel_UsesTheConfiguredOne()
    {
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions()),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var config = process.Launched!.Environment![OpencodeConfig.Variable];

        config.ShouldContain("\"model\":\"opencode-go/deepseek-v4.1-flash\"", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_VariantConfigured_PassesItAndReportsItAsEffort()
    {
        // opencode's variant is its word for effort, so a configured one is both passed on the
        // command line and reported, to be recorded on the step.
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions { Variant = "high" }),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--variant");

        at.ShouldBeGreaterThanOrEqualTo(0, "--variant was not passed");
        arguments[at + 1].ShouldBe("high");
        ((IAgentHarness)harness).Effort.ShouldBe("high");
    }

    [Fact]
    public async Task RunAsync_NoVariantConfigured_PassesNoneAndReportsNoEffort()
    {
        // With none set the provider's own default applies, and the tool does not know it, so it
        // records nothing rather than a guess.
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions()),
            NullLogger<OpencodeHarness>.Instance);

        await Drain(harness, new AgentRunRequest { WorkingDirectory = ".", Prompt = "hello" });

        process.Launched!.Arguments.ShouldNotContain("--variant");
        ((IAgentHarness)harness).Effort.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_Always_NamesTheWorkingCopyAsTheDirectoryAndInTheEnvironment()
    {
        // Starting the process in the folder is not enough: opencode follows an inherited PWD and
        // would edit whichever repository the server was started from. Both are asserted because
        // --dir covers opencode itself and the variable covers anything it starts in turn.
        var process = new CapturedStreamingProcessRunner();
        var harness = new OpencodeHarness(
            process,
            new ProcessRunner(),
            Options.Create(new OpencodeOptions()),
            NullLogger<OpencodeHarness>.Instance);

        var copy = Path.Combine(Path.GetTempPath(), "runs", "121-worktree");

        await Drain(harness, new AgentRunRequest { WorkingDirectory = copy, Prompt = "hello" });

        var arguments = process.Launched!.Arguments.ToList();
        var at = arguments.IndexOf("--dir");

        at.ShouldBeGreaterThanOrEqualTo(0, "--dir was not passed");
        arguments[at + 1].ShouldBe(copy);
        process.Launched.WorkingDirectory.ShouldBe(copy);
        process.Launched.Environment!["PWD"].ShouldBe(copy);
    }

    [NeedsOpencodeCliFact]
    public async Task RunAsync_RealOpencode_RefusesGitRunsCommandAndFinishes()
    {
        var workspace = new TempFolder("kn-opencode-");

        try
        {
            var harness = new OpencodeHarness(
                new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance),
                new ProcessRunner(),
                Options.Create(new OpencodeOptions()),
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
        finally
        {
            workspace.Dispose();
        }
    }

    private static async Task Drain(IAgentHarness harness, AgentRunRequest request)
    {
        await foreach (var _ in harness.RunAsync(request))
        {
        }
    }
}
