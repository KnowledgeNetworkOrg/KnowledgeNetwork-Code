using System.Diagnostics;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// What the streaming runner promises, checked against a program that is awkward on purpose.
/// </summary>
public sealed class StreamingProcessRunnerTests(FakeAgentRun run) : IClassFixture<FakeAgentRun>
{
    private static StreamingProcessRunner NewRunner() =>
        new(NullLogger<StreamingProcessRunner>.Instance);

    [NeedsNodeFact]
    public void StreamAsync_Always_StartsWithStartedEvent()
    {
        var started = Assert.IsType<ProcessStarted>(run.Events[0]);
        Assert.True(started.ProcessId > 0);
    }

    [NeedsNodeFact]
    public void StreamAsync_Always_EndsWithOneEndedEvent()
    {
        Assert.IsType<ProcessEnded>(run.Events[^1]);
        Assert.Single(run.Events.OfType<ProcessEnded>());
    }

    [NeedsNodeFact]
    public void StreamAsync_NonZeroExit_ReportsExitCode()
    {
        // The stand-in exits 3. Whether that counts as a failure is the caller's business, so it
        // arrives as a value in the same sequence as everything else.
        Assert.Equal(ProcessOutcome.Exited, run.Ended.Outcome);
        Assert.Equal(3, run.Ended.ExitCode);
        Assert.False(run.Ended.Succeeded);
    }

    [NeedsNodeFact]
    public void StreamAsync_RecordLargerThanOneRead_Reassembles()
    {
        // 40,000 characters against an 8,192-character read buffer: this record cannot arrive in
        // one read, and a reader that assumed it could would hand on a truncated event.
        var huge = Assert.Single(run.OutputLines, line => line.Text.Length > 40_000);

        var json = Assert.IsType<JsonOutputLine>(huge);
        Assert.Equal("tool_result", (string?)json.Json["kind"]);
        Assert.Equal(40_000, ((string?)json.Json["payload"])?.Length);
    }

    [NeedsNodeFact]
    public void StreamAsync_RecordWrittenInHalves_Reassembles()
    {
        // The stand-in writes the first half, waits 200ms, then writes the rest. Holding the half
        // line rather than emitting it is the whole behaviour under test.
        var halves = run.OutputLines
            .OfType<JsonOutputLine>()
            .Where(line => line.Json["half"] is not null)
            .ToList();

        var reassembled = Assert.Single(halves);
        Assert.Equal("reassembled", (string?)reassembled.Json["half"]);
    }

    [NeedsNodeFact]
    public void StreamAsync_FinalLineWithoutNewline_EmitsIt()
    {
        // The stand-in writes its closing record and exits without a line ending. A reader that
        // only emitted on seeing a newline would lose the most interesting event of the run.
        var closing = run.OutputLines
            .OfType<JsonOutputLine>()
            .Where(line => (string?)line.Json["type"] == "result");

        Assert.Single(closing);
    }

    [NeedsNodeFact]
    public void StreamAsync_NotJson_ReportsMalformed()
    {
        // Reported rather than dropped: a line nobody can parse is often the one that explains a
        // failure.
        var malformed = Assert.Single(run.Events.OfType<MalformedOutputLine>());

        Assert.Equal("this line is not json", malformed.Text);
        Assert.NotEmpty(malformed.Reason);

        // Still a line, so a caller that only knows about lines is not silently missing one.
        Assert.IsAssignableFrom<ProcessOutputLine>(malformed);
    }

    [NeedsNodeFact]
    public void StreamAsync_BlankLines_EmitsNothing()
    {
        Assert.DoesNotContain(run.OutputLines, line => string.IsNullOrWhiteSpace(line.Text));
        Assert.DoesNotContain(
            run.Events.OfType<ProcessErrorLine>(),
            line => string.IsNullOrWhiteSpace(line.Text));
    }

    [NeedsNodeFact]
    public void StreamAsync_StandardError_KeptApartFromOutput()
    {
        // For an agent these mean different things: output is the agent talking, standard error is
        // the program failing. Merging them would lose that exactly when it matters.
        var complaint = Assert.Single(run.Events.OfType<ProcessErrorLine>());
        Assert.Contains("complaint", complaint.Text);

        Assert.DoesNotContain(run.OutputLines, line => line.Text.Contains("complaint"));
    }

    [NeedsNodeFact]
    public void StreamAsync_StandardError_CarriedOnEndedEvent()
    {
        Assert.Contains("complaint", run.Ended.StandardError);
    }

    [NeedsNodeFact]
    public void StreamAsync_ProgramStillRunning_HandsOverOutput()
    {
        // The point of the whole card. If events only arrived at exit, this would be a waiting
        // tool rather than a watching one.
        var lastArrival = run.Arrivals[^1];
        var arrivedEarly = run.Arrivals.Count(at => at < lastArrival - TimeSpan.FromMilliseconds(400));

        Assert.True(
            arrivedEarly >= 3,
            $"expected several events well before the run ended, saw {arrivedEarly} of {run.Arrivals.Count}");
    }

    [NeedsNodeFact]
    public async Task StreamAsync_TimeLimitReached_EndsWithTimedOut()
    {
        // By the time a limit is reached the caller is holding everything the run produced, and
        // unwinding a stack is a poor way to say "and then it stopped".
        var events = new List<ProcessEvent>();

        await foreach (var next in NewRunner().StreamAsync(new StreamingProcessRequest
        {
            FileName = "node",
            Arguments = ["-e", "setInterval(() => {}, 1000);"],
            Timeout = TimeSpan.FromSeconds(1),
        }))
        {
            events.Add(next);
        }

        var ended = Assert.Single(events.OfType<ProcessEnded>());

        Assert.Equal(ProcessOutcome.TimedOut, ended.Outcome);
        Assert.Null(ended.ExitCode);
        Assert.False(ended.Succeeded);
        Assert.True(ended.Duration < TimeSpan.FromSeconds(20), "it should have been killed at the limit");
    }

    [Fact]
    public async Task StreamAsync_ProgramCannotStart_Throws()
    {
        // There is no subscription to report into, so this is the one ending that is an exception.
        var runner = NewRunner();

        await Assert.ThrowsAsync<ProcessRunException>(async () =>
        {
            await foreach (var _ in runner.StreamAsync(new StreamingProcessRequest
            {
                FileName = "definitely-not-a-real-program-2c9f41",
                Arguments = [],
            }))
            {
            }
        });
    }

    [Fact]
    public async Task StreamAsync_NoWorkingDirectory_Throws()
    {
        var runner = NewRunner();

        var thrown = await Assert.ThrowsAsync<ProcessRunException>(async () =>
        {
            await foreach (var _ in runner.StreamAsync(new StreamingProcessRequest
            {
                FileName = "node",
                Arguments = ["-e", "0"],
                WorkingDirectory = Path.Combine(Path.GetTempPath(), "no-such-directory-2c9f41"),
            }))
            {
            }
        });

        Assert.Contains("does not exist", thrown.Message);
    }

    [NeedsNodeFact]
    public async Task StreamAsync_StandardInputGiven_WritesThenCloses()
    {
        // Closing it is what stops a program waiting forever for something nobody will type.
        var lines = new List<string>();

        await foreach (var next in NewRunner().StreamAsync(new StreamingProcessRequest
        {
            FileName = "node",
            Arguments =
            [
                "-e",
                "let b='';process.stdin.on('data',d=>b+=d);" +
                "process.stdin.on('end',()=>process.stdout.write(JSON.stringify({got:b})+'\\n'));",
            ],
            StandardInput = "a prompt\nwith a second line",
            Timeout = TimeSpan.FromSeconds(30),
        }))
        {
            if (next is ProcessOutputLine line)
            {
                lines.Add(line.Text);
            }
        }

        Assert.Contains(lines, line => line.Contains("with a second line"));
    }

    [NeedsNodeFact]
    public async Task StreamAsync_CallerWalksAway_KillsProgram()
    {
        // A caller that stops caring must not leave a program running. Abandoning the sequence is
        // how that happens in practice: a browser tab closing, a run being discarded.
        var processId = 0;

        await foreach (var next in NewRunner().StreamAsync(new StreamingProcessRequest
        {
            FileName = "node",
            Arguments = ["-e", "setInterval(() => {}, 1000);"],
        }))
        {
            processId = Assert.IsType<ProcessStarted>(next).ProcessId;
            break;
        }

        Assert.True(processId > 0);
        Assert.True(await HasStopped(processId), "the abandoned program was still running");
    }

    [NeedsNodeFact]
    public async Task StreamAsync_CallerCancels_Throws()
    {
        // Unlike a time limit, this one the caller asked for, and .NET callers expect a throw.
        using var cancelling = new CancellationTokenSource();
        var runner = NewRunner();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var next in runner.StreamAsync(
                new StreamingProcessRequest
                {
                    FileName = "node",
                    Arguments = ["-e", "setInterval(() => {}, 1000);"],
                },
                cancelling.Token))
            {
                if (next is ProcessStarted)
                {
                    await cancelling.CancelAsync();
                }
            }
        });
    }

    /// <summary>
    /// The streaming runner against the real Claude Code CLI.
    /// </summary>
    /// <remarks>
    /// The stand-in agent proves the mechanics. This proves them against the thing the whole tool
    /// actually depends on — that a real agent's output arrives while it is working, in a shape
    /// this reader survives.
    /// <para>
    /// Off unless asked for: set <c>KN_RUN_AGENT_TESTS=1</c>. It spends allowance and takes seconds
    /// rather than milliseconds, so every build should not pay for it.
    /// </para>
    /// <para>
    /// The launch line here is the one recorded in issue #31 and is not this project's copy of it.
    /// Owning that line is the agent harness's job, not the pipe's; this only needs a real agent to
    /// point at.
    /// </para>
    /// </remarks>
    [NeedsClaudeCliFact]
    public async Task StreamAsync_RealClaudeCode_ArrivesLiveAndParses()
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

            var events = new List<ProcessEvent>();
            var arrivals = new List<TimeSpan>();
            var clock = Stopwatch.StartNew();

            await foreach (var next in NewRunner()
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

    private static async Task<bool> HasStopped(int processId)
    {
        // Killing a process tree is not instant, so give it a moment rather than racing it.
        for (var attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                using var found = Process.GetProcessById(processId);

                if (found.HasExited)
                {
                    return true;
                }
            }
            catch (ArgumentException)
            {
                // No such process: it is gone.
                return true;
            }

            await Task.Delay(100);
        }

        return false;
    }
}
