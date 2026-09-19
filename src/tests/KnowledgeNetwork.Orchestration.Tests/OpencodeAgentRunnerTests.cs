using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The opencode runner against the real opencode CLI, launched exactly as a run launches it.
/// </summary>
/// <remarks>
/// The recording in <see cref="OpencodeEventReaderTests"/> proves the reader. This proves the rest
/// of the launch — that opencode can be started at all, that the prompt arrives on standard input,
/// and that the agent definition handed over in <see cref="OpencodeConfig"/> is the one that loads,
/// because the git command below is refused only if its rules are in force.
/// <para>
/// Off unless asked for: set <c>KN_RUN_AGENT_TESTS=1</c>. It spends allowance — about a fifth of a
/// cent on the default model on 2026-09-18.
/// </para>
/// </remarks>
public sealed class OpencodeAgentRunnerTests
{
    [NeedsOpencodeCliFact]
    public async Task RunAsync_RealOpencode_RefusesGitRunsCommandAndFinishes()
    {
        var workspace = Directory.CreateTempSubdirectory("kn-opencode-");

        try
        {
            var runner = new OpencodeAgentRunner(
                new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance),
                new ProcessRunner(),
                Options.Create(new OpencodeOptions()),
                NullLogger<OpencodeAgentRunner>.Instance);

            var events = new List<AgentEvent>();

            await foreach (var next in runner.RunAsync(new AgentRunRequest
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
}
