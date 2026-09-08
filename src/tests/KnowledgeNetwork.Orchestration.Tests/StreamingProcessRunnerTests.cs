using System.Diagnostics;
using KnowledgeNetwork.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Runs the stand-in agent once and remembers everything it produced, along with when each piece
/// arrived.
/// </summary>
/// <remarks>
/// Shared rather than repeated per test: the stand-in deliberately takes about a second, because
/// half of what is being checked is that output arrives during that second rather than at the end
/// of it, and paying for that once is enough.
/// </remarks>
public sealed class FakeAgentRun : IAsyncLifetime
{
    public List<ProcessEvent> Events { get; } = [];

    /// <summary>How far into the run each event arrived.</summary>
    public List<TimeSpan> Arrivals { get; } = [];

    public ProcessEnded Ended => Events.OfType<ProcessEnded>().Single();

    public IReadOnlyList<ProcessOutputLine> OutputLines =>
        Events.OfType<ProcessOutputLine>().ToList();

    public async Task InitializeAsync()
    {
        var runner = new StreamingProcessRunner(NullLogger<StreamingProcessRunner>.Instance);
        var script = Path.Combine(AppContext.BaseDirectory, "StandIns", "fake-agent.js");

        var clock = Stopwatch.StartNew();

        await foreach (var next in runner
            .StreamAsync(new StreamingProcessRequest
            {
                FileName = "node",
                Arguments = [script],
                Timeout = TimeSpan.FromMinutes(1),
            })
            .AsJsonLines())
        {
            Events.Add(next);
            Arrivals.Add(clock.Elapsed);
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

/// <summary>
/// What the streaming runner promises, checked against a program that is awkward on purpose.
/// </summary>
public sealed class StreamingProcessRunnerTests(FakeAgentRun run) : IClassFixture<FakeAgentRun>
{
    private static StreamingProcessRunner NewRunner() =>
        new(NullLogger<StreamingProcessRunner>.Instance);

    [NeedsNodeFact]
    public void Says_the_program_started_before_anything_it_wrote()
    {
        var started = Assert.IsType<ProcessStarted>(run.Events[0]);
        Assert.True(started.ProcessId > 0);
    }

    [NeedsNodeFact]
    public void Reports_how_the_program_ended_last_and_only_once()
    {
        Assert.IsType<ProcessEnded>(run.Events[^1]);
        Assert.Single(run.Events.OfType<ProcessEnded>());
    }

    [NeedsNodeFact]
    public void Reports_a_non_zero_exit_as_a_result_rather_than_an_exception()
    {
        // The stand-in exits 3. Whether that counts as a failure is the caller's business, so it
        // arrives as a value in the same sequence as everything else.
        Assert.Equal(ProcessOutcome.Exited, run.Ended.Outcome);
        Assert.Equal(3, run.Ended.ExitCode);
        Assert.False(run.Ended.Succeeded);
    }

    [NeedsNodeFact]
    public void Reassembles_a_record_far_larger_than_one_read()
    {
        // 40,000 characters against an 8,192-character read buffer: this record cannot arrive in
        // one read, and a reader that assumed it could would hand on a truncated event.
        var huge = Assert.Single(run.OutputLines, line => line.Text.Length > 40_000);

        var json = Assert.IsType<JsonOutputLine>(huge);
        Assert.Equal("tool_result", (string?)json.Json["kind"]);
        Assert.Equal(40_000, ((string?)json.Json["payload"])?.Length);
    }

    [NeedsNodeFact]
    public void Reassembles_a_record_written_in_two_pieces_with_a_gap_between_them()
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
    public void Emits_a_final_line_that_never_got_a_newline()
    {
        // The stand-in writes its closing record and exits without a line ending. A reader that
        // only emitted on seeing a newline would lose the most interesting event of the run.
        var closing = run.OutputLines
            .OfType<JsonOutputLine>()
            .Where(line => (string?)line.Json["type"] == "result");

        Assert.Single(closing);
    }

    [NeedsNodeFact]
    public void Reports_a_line_that_is_not_json_rather_than_dropping_it()
    {
        var malformed = Assert.Single(run.Events.OfType<MalformedOutputLine>());

        Assert.Equal("this line is not json", malformed.Text);
        Assert.NotEmpty(malformed.Reason);

        // Still a line, so a caller that only knows about lines is not silently missing one.
        Assert.IsAssignableFrom<ProcessOutputLine>(malformed);
    }

    [NeedsNodeFact]
    public void Does_not_emit_lines_that_carry_nothing()
    {
        Assert.DoesNotContain(run.OutputLines, line => string.IsNullOrWhiteSpace(line.Text));
        Assert.DoesNotContain(
            run.Events.OfType<ProcessErrorLine>(),
            line => string.IsNullOrWhiteSpace(line.Text));
    }

    [NeedsNodeFact]
    public void Keeps_standard_error_apart_from_output()
    {
        // For an agent these mean different things: output is the agent talking, standard error is
        // the program failing. Merging them would lose that exactly when it matters.
        var complaint = Assert.Single(run.Events.OfType<ProcessErrorLine>());
        Assert.Contains("complaint", complaint.Text);

        Assert.DoesNotContain(run.OutputLines, line => line.Text.Contains("complaint"));
    }

    [NeedsNodeFact]
    public void Carries_what_was_written_to_standard_error_on_the_closing_event()
    {
        Assert.Contains("complaint", run.Ended.StandardError);
    }

    [NeedsNodeFact]
    public void Hands_over_output_while_the_program_is_still_running()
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
    public async Task Ends_with_a_timed_out_event_rather_than_throwing()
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
    public async Task Throws_when_the_program_cannot_be_started()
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
    public async Task Throws_when_the_working_directory_does_not_exist()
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
    public async Task Writes_standard_input_and_then_closes_it()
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
    public async Task Kills_the_program_when_the_caller_walks_away()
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
    public async Task Passes_the_callers_own_cancellation_on_as_an_exception()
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
