using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The streaming runner against the real Claude Code CLI.
/// </summary>
/// <remarks>
/// The stand-in agent proves the mechanics. This proves them against the thing the whole tool
/// actually depends on — that a real agent's output arrives while it is working, in a shape this
/// reader survives.
/// <para>
/// Off unless asked for: set <c>KN_RUN_AGENT_TESTS=1</c>. It spends allowance and takes seconds
/// rather than milliseconds, so every build should not pay for it.
/// </para>
/// <para>
/// The launch line here is the one recorded in issue #31 and is not this project's copy of it.
/// Owning that line is the agent runner's job, not the pipe's; this only needs a real agent to
/// point at.
/// </para>
/// </remarks>
public sealed class RealAgentStreamingTests
{
    [NeedsClaudeCliFact]
    public async Task A_real_agent_run_arrives_as_it_happens_and_every_line_parses()
    {
        var workspace = Directory.CreateTempSubdirectory("kn-agent-stream-");

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(workspace.FullName, "NOTES.md"),
                "alpha\nbravo\ncharlie\ndelta\n");

            // Nothing inherited from whoever's machine this is: a run that accepts the local
            // settings is not a run anybody can reproduce.
            var settings = Path.Combine(workspace.FullName, "isolated-settings.json");
            await File.WriteAllTextAsync(settings, "{}");

            var runner = new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance);

            var events = new List<ProcessEvent>();
            var arrivals = new List<TimeSpan>();
            var clock = System.Diagnostics.Stopwatch.StartNew();

            await foreach (var next in runner
                .StreamAsync(new StreamingProcessRequest
                {
                    FileName = "claude",
                    Arguments =
                    [
                        "-p",
                        "--output-format", "stream-json",
                        "--verbose",
                        "--include-partial-messages",
                        "--permission-mode", "bypassPermissions",
                        "--permission-prompts", "none",
                        "--model", "sonnet",
                        "--disallowedTools",
                        "Bash(git *)", "Bash(gh *)", "Bash(docker *)", "AskUserQuestion",
                        "--disable-slash-commands",
                        "--strict-mcp-config",
                        "--settings", settings,
                    ],
                    WorkingDirectory = workspace.FullName,
                    StandardInput = "Read NOTES.md in this directory and reply with only the "
                                  + "number of lines it contains. Do not write any files.",
                    Timeout = TimeSpan.FromMinutes(5),
                })
                .AsJsonLines())
            {
                events.Add(next);
                arrivals.Add(clock.Elapsed);
            }

            var ended = Assert.Single(events.OfType<ProcessEnded>());

            Assert.Equal(ProcessOutcome.Exited, ended.Outcome);
            Assert.Equal(0, ended.ExitCode);

            // Every line the agent wrote was a complete, parseable record. One malformed line
            // would mean the reader cut something in the wrong place.
            Assert.Empty(events.OfType<MalformedOutputLine>());

            var parsed = events.OfType<JsonOutputLine>().ToList();
            Assert.True(parsed.Count > 5, $"only {parsed.Count} events arrived");

            // The run announced itself and reported a result: the two ends of a real run.
            Assert.Contains(parsed, line => (string?)line.Json["type"] == "system");
            Assert.Contains(parsed, line => (string?)line.Json["type"] == "result");

            // And the whole point: output during the run, not a heap at the end.
            var earlier = arrivals.Count(at => at < ended.Duration - TimeSpan.FromSeconds(1));
            Assert.True(
                earlier >= 3,
                $"expected events well before the run ended, saw {earlier} of {arrivals.Count} "
                + $"across {ended.Duration.TotalSeconds:0.0}s");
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
