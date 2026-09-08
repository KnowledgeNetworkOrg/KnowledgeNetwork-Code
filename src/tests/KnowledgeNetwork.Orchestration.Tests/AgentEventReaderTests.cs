using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Agents;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The translation from Claude Code's own JSON into this project's words, checked against a real
/// run rather than against an imagined one.
/// </summary>
/// <remarks>
/// The recording was captured on 2026-09-08 from Claude Code 2.1.265, running a two-part task
/// chosen to produce every shape that matters: reading a file, and being denied a git command. It
/// is redacted of machine paths and kept verbatim otherwise.
/// <para>
/// Testing against a recording rather than hand-written JSON is the point. Hand-written samples
/// test that the reader agrees with whoever wrote them, which is nobody useful.
/// </para>
/// </remarks>
public sealed class AgentEventReaderTests
{
    private static readonly IReadOnlyList<AgentEvent> RealRun = Replay("one-real-run.jsonl");

    [Fact]
    public void Says_the_run_started_with_the_model_actually_used()
    {
        var started = Assert.Single(RealRun.OfType<AgentRunStarted>());

        Assert.Equal("claude-sonnet-5", started.Model);
        Assert.False(string.IsNullOrWhiteSpace(started.SessionId));

        // 28 tools and no skills is the isolated configuration working. It was 77 and 57 when the
        // agent was inheriting the machine's own settings.
        Assert.Equal(28, started.ToolCount);
    }

    [Fact]
    public void Reports_a_denied_command_as_a_refusal_and_not_as_a_fault()
    {
        // The central rule of this project, arriving as its own kind of event. Anything that
        // reported this as an error would show a person a broken run when nothing is broken.
        var refused = Assert.Single(RealRun.OfType<AgentRefused>());

        Assert.Contains("git status --short", refused.Reason);
        Assert.Contains("denied", refused.Reason);

        Assert.Empty(RealRun.OfType<AgentTrouble>());
    }

    [Fact]
    public void Carries_the_command_a_tool_was_used_with_and_not_only_its_name()
    {
        // "Used Bash" says nothing. Which command it tried is the whole content of the event, and
        // it has to read well whether the model works through the shell or through the file tools.
        var used = RealRun.OfType<AgentUsedTool>().ToList();

        Assert.Contains(used, u => u.Tool == "Bash" && u.Summary == "git status --short");
        Assert.Contains(used, u => u.Tool == "Read" && u.Summary.Contains("NOTES.md"));
    }

    [Fact]
    public void Marks_the_tool_result_of_a_refused_call_as_failed()
    {
        var returned = RealRun.OfType<AgentToolReturned>().ToList();

        Assert.Contains(returned, r => r.Failed && r.Summary.Contains("denied"));
        Assert.Contains(returned, r => !r.Failed && r.Summary.Contains("alpha"));
    }

    [Fact]
    public void Reads_how_much_allowance_is_left_while_the_run_is_still_going()
    {
        // It arrives during the run, not at the end, which is what lets a run out of allowance be
        // seen coming rather than met as a crash.
        var allowance = Assert.Single(RealRun.OfType<AgentAllowance>());

        Assert.InRange(allowance.FiveHourUsed ?? -1, 0, 1);
        Assert.InRange(allowance.SevenDayUsed ?? -1, 0, 1);
    }

    [Fact]
    public void Ends_with_one_finished_event_carrying_the_agents_closing_words()
    {
        var finished = Assert.Single(RealRun.OfType<AgentRunFinished>());

        Assert.Equal(AgentOutcome.Succeeded, finished.Outcome);
        Assert.Equal(3, finished.Turns);
        Assert.True(finished.Duration > TimeSpan.Zero);
        Assert.Contains("4 lines", finished.Text);

        // A size measurement wearing a currency symbol: on a subscription nothing is billed.
        Assert.NotNull(finished.SizeInDollars);
    }

    [Fact]
    public void Says_nothing_about_housekeeping()
    {
        // The real run contains two "thinking_tokens" lines and an empty thinking block. None of
        // them is something a person watching a run wants to be shown.
        Assert.Empty(RealRun.OfType<AgentThought>());
    }

    [Theory]
    [InlineData("""{"type":"stream_event","event":{"type":"content_block_delta"}}""")]
    [InlineData("""{"type":"system","subtype":"status","message":"anything"}""")]
    [InlineData("""{"type":"something_invented_next_year","payload":{}}""")]
    [InlineData("""{"type":"rate_limit_event","rate_limit_info":{}}""")]
    [InlineData("""[1,2,3]""")]
    public void Produces_nothing_for_a_line_it_has_no_word_for(string line)
    {
        // A vendor adding a field, or a kind, must never stop a run.
        Assert.Empty(AgentEventReader.Translate(JsonNode.Parse(line)));
    }

    [Fact]
    public void Calls_running_out_of_allowance_something_other_than_a_failure()
    {
        // Reporting this as the card failing would send someone looking for a bug in work that was
        // going fine. This shape has never been observed, so the recognition is deliberately
        // matched on words and is the first thing to correct when a real run stops this way.
        var line = """
            {"type":"result","subtype":"error_during_execution","is_error":true,
             "result":"Claude usage limit reached. Your limit will reset at 3pm.",
             "duration_ms":900,"num_turns":1}
            """;

        var finished = Assert.IsType<AgentRunFinished>(Assert.Single(AgentEventReader.Translate(JsonNode.Parse(line))));

        Assert.Equal(AgentOutcome.OutOfAllowance, finished.Outcome);
    }

    [Fact]
    public void Calls_an_ordinary_failure_a_failure()
    {
        var line = """
            {"type":"result","subtype":"error_max_turns","is_error":true,
             "result":"Ran out of turns.","duration_ms":900,"num_turns":40}
            """;

        var finished = Assert.IsType<AgentRunFinished>(Assert.Single(AgentEventReader.Translate(JsonNode.Parse(line))));

        Assert.Equal(AgentOutcome.Failed, finished.Outcome);
    }

    [Fact]
    public void Turns_one_busy_assistant_turn_into_several_events()
    {
        // An agent that speaks and then calls two tools did three things, and a view that showed
        // one would be lying about what happened.
        var line = """
            {"type":"assistant","message":{"content":[
              {"type":"text","text":"Looking at two files."},
              {"type":"tool_use","name":"Read","input":{"file_path":"a.cs"}},
              {"type":"tool_use","name":"Read","input":{"file_path":"b.cs"}}
            ]}}
            """;

        var events = AgentEventReader.Translate(JsonNode.Parse(line));

        Assert.Equal(3, events.Count);
        Assert.IsType<AgentSaid>(events[0]);
        Assert.Equal("a.cs", Assert.IsType<AgentUsedTool>(events[1]).Summary);
        Assert.Equal("b.cs", Assert.IsType<AgentUsedTool>(events[2]).Summary);
    }

    [Fact]
    public void Keeps_a_tool_call_legible_when_it_recognises_none_of_its_arguments()
    {
        var line = """
            {"type":"assistant","message":{"content":[
              {"type":"tool_use","name":"SomethingNew","input":{"target":"the moon"}}
            ]}}
            """;

        var used = Assert.IsType<AgentUsedTool>(Assert.Single(AgentEventReader.Translate(JsonNode.Parse(line))));

        Assert.Equal("SomethingNew", used.Tool);
        Assert.Contains("the moon", used.Summary);
    }

    private static IReadOnlyList<AgentEvent> Replay(string recording)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Recordings", recording);

        return
        [
            .. File.ReadAllLines(path)
                .Where(line => line.Trim().Length > 0)
                .SelectMany(line => AgentEventReader.Translate(JsonNode.Parse(line))),
        ];
    }
}
