using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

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

        Assert.Contains("\"model\":\"overridden\"", config);
        Assert.DoesNotContain("deepseek-v4-flash-vision-exp", config);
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

        Assert.Contains("\"model\":\"opencode/deepseek-v4-flash-vision-exp\"", config);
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

        Assert.True(at >= 0, "--variant was not passed");
        Assert.Equal("high", arguments[at + 1]);
        Assert.Equal("high", ((IAgentHarness)harness).Effort);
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

        Assert.DoesNotContain("--variant", process.Launched!.Arguments);
        Assert.Null(((IAgentHarness)harness).Effort);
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

        Assert.True(at >= 0, "--dir was not passed");
        Assert.Equal(copy, arguments[at + 1]);
        Assert.Equal(copy, process.Launched.WorkingDirectory);
        Assert.Equal(copy, process.Launched.Environment!["PWD"]);
    }

    [NeedsOpencodeCliFact]
    public async Task RunAsync_RealOpencode_RefusesGitRunsCommandAndFinishes()
    {
        var workspace = Directory.CreateTempSubdirectory("kn-opencode-");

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
                WorkingDirectory = workspace.FullName,
                Prompt = "Run these two shell commands, one at a time, each as its own tool call: "
                       + "1) git status 2) echo OKMARKER . Then say in one line what each did. "
                       + "Do not write any files.",
                Timeout = TimeSpan.FromMinutes(5),
            }))
            {
                events.Add(next);
            }

            var finished = Assert.Single(events.OfType<AgentRunFinished>());
            Assert.True(
                finished.Outcome == AgentOutcome.Succeeded,
                $"{finished.Outcome}: {finished.Text}");

            Assert.Contains(events, e => e is AgentRefused);
            Assert.Contains(events, e => e is AgentToolReturned { Failed: false } r && r.Summary.Contains("OKMARKER"));
            Assert.NotNull(finished.SizeInDollars);
        }
        finally
        {
            try
            {
                workspace.Delete(recursive: true);
            }
            catch (IOException)
            {
                // A temporary directory left behind is not worth failing a passing test over.
            }
        }
    }

    private static async Task Drain(IAgentHarness harness, AgentRunRequest request)
    {
        await foreach (var _ in harness.RunAsync(request))
        {
        }
    }
}
