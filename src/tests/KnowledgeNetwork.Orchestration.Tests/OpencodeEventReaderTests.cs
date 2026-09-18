using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Agents;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// The translation from opencode's own JSON into this project's words, checked against a real run
/// rather than against an imagined one.
/// </summary>
/// <remarks>
/// The recording was captured on 2026-09-18 from opencode 1.18.31 via <c>run --format json</c>,
/// asked to run a git command and then an echo, so it contains every shape that matters: a denied
/// command, a command that ran, and the closing words. It is redacted of machine paths and kept
/// verbatim otherwise. Testing against a recording rather than hand-written JSON is the point, as it
/// is for <see cref="AgentEventReaderTests"/>.
/// </remarks>
public sealed class OpencodeEventReaderTests
{
    private const string Model = "opencode/deepseek-v4-flash-vision-exp";

    private static readonly IReadOnlyList<AgentEvent> RealRun = Replay("opencode-one-real-run.jsonl");

    [Fact]
    public void Says_the_run_started_once_with_the_model_and_session()
    {
        // opencode opens several steps over one run, so only the first may count as the run starting.
        var started = Assert.Single(RealRun.OfType<AgentRunStarted>());

        Assert.Equal(Model, started.Model);
        Assert.False(string.IsNullOrWhiteSpace(started.SessionId));

        // opencode does not announce its loaded tools on the wire, so this is the runner's own zero.
        Assert.Equal(0, started.ToolCount);
    }

    [Fact]
    public void Reports_a_denied_command_as_a_refusal_and_not_as_a_fault()
    {
        // The central rule, arriving in opencode's own words. Anything that reported this as an
        // error would show a person a broken run when nothing is broken.
        var refused = Assert.Single(RealRun.OfType<AgentRefused>());

        Assert.Contains("prevents", refused.Reason, StringComparison.OrdinalIgnoreCase);

        Assert.Empty(RealRun.OfType<AgentTrouble>());
    }

    [Fact]
    public void Carries_the_command_a_tool_was_used_with_and_not_only_its_name()
    {
        var used = RealRun.OfType<AgentUsedTool>().ToList();

        Assert.Contains(used, u => u.Tool == "bash" && u.Summary == "git status");
        Assert.Contains(used, u => u.Tool == "bash" && u.Summary == "echo OKMARKER");
    }

    [Fact]
    public void Marks_a_successful_tool_result_as_not_failed()
    {
        // A denied call is reported as a refusal only, never also as a tool result — the refusal is
        // the whole account of it. So the only tool result here is the echo that ran.
        var returned = Assert.Single(RealRun.OfType<AgentToolReturned>());

        Assert.False(returned.Failed);
        Assert.Contains("OKMARKER", returned.Summary);
    }

    [Fact]
    public void Ends_with_one_finished_event_carrying_the_agents_closing_words()
    {
        var finished = Assert.Single(RealRun.OfType<AgentRunFinished>());

        Assert.Equal(AgentOutcome.Succeeded, finished.Outcome);
        Assert.True(finished.Duration > TimeSpan.Zero);
        Assert.Contains("git status", finished.Text);
        Assert.Contains("OKMARKER", finished.Text);

        // opencode prices each step on its own, so the run's cost is the sum of both steps — the
        // last step alone came to under a fifth of it.
        Assert.Equal(0.0016548m + 0.000374108m, finished.SizeInDollars);

        // Two calls to the model, one per step: a turn, in the sense Claude Code counts them.
        Assert.Equal(2, finished.Turns);
        Assert.False(string.IsNullOrWhiteSpace(finished.SessionId));
    }

    // The next two lines are from a second real run, captured the same day through the same agent
    // definition, and kept verbatim apart from the ids, which were shortened.

    [Fact]
    public void A_command_that_ran_and_failed_is_a_failed_tool_result()
    {
        // opencode calls this "completed": the command ran. Only the exit code beside the output
        // says the build failed, and a check that read this as a pass would pass a broken build.
        var line = """
            {"type":"tool_use","timestamp":1789749130279,"sessionID":"ses_f4aa","part":{"type":"tool","tool":"bash","callID":"call_7127","state":{"status":"completed","input":{"command":"dotnet build nothing-here.csproj"},"output":"MSBUILD : error MSB1009: Project file does not exist.\r\nSwitch: nothing-here.csproj\r\n","metadata":{"output":"MSBUILD : error MSB1009: Project file does not exist.\r\nSwitch: nothing-here.csproj\r\n","exit":1,"truncated":false},"title":"dotnet build nothing-here.csproj"}}}
            """;

        var events = new OpencodeEventReader(Model).Translate(JsonNode.Parse(line));

        var returned = Assert.Single(events.OfType<AgentToolReturned>());
        Assert.True(returned.Failed);
        Assert.Contains("MSB1009", returned.Summary);
        Assert.DoesNotContain(events, e => e is AgentRefused);
    }

    [Fact]
    public void A_git_command_hidden_behind_another_command_is_still_refused()
    {
        var line = """
            {"type":"tool_use","timestamp":1789749131353,"sessionID":"ses_f4aa","part":{"type":"tool","tool":"bash","callID":"call_9f75","state":{"status":"error","input":{"command":"cd . && git status ."},"error":"The user has specified a rule which prevents you from using this specific tool call. Here are some of the relevant rules [{\"permission\":\"bash\",\"pattern\":\"git *\",\"action\":\"deny\"}]"}}}
            """;

        var events = new OpencodeEventReader(Model).Translate(JsonNode.Parse(line));

        Assert.Equal("cd . && git status .", Assert.IsType<AgentUsedTool>(events[0]).Summary);
        Assert.IsType<AgentRefused>(Assert.Single(events.Skip(1)));
    }

    [Fact]
    public void An_error_that_only_mentions_a_rule_is_not_a_refusal()
    {
        // Words like "rule" and "denied" belong to ordinary failures too. Only opencode's own
        // sentence means the central rule stepped in.
        var line = """
            {"type":"tool_use","part":{"type":"tool","tool":"write",
             "state":{"status":"error","input":{"filePath":"src/a.ts"},"error":"Access denied: lint rule no-unused-vars failed"}}}
            """;

        var events = new OpencodeEventReader(Model).Translate(JsonNode.Parse(line));

        Assert.DoesNotContain(events, e => e is AgentRefused);
        Assert.True(Assert.Single(events.OfType<AgentToolReturned>()).Failed);
    }

    [Fact]
    public void An_ordinary_tool_error_is_a_failure_and_never_a_refusal()
    {
        var line = """
            {"type":"tool_use","part":{"type":"tool","tool":"bash",
             "state":{"status":"error","input":{"command":"dotnet test"},"error":"the build did not compile"}}}
            """;

        var events = new OpencodeEventReader(Model).Translate(JsonNode.Parse(line));

        Assert.Equal(2, events.Count);
        Assert.IsType<AgentUsedTool>(events[0]);
        Assert.True(Assert.IsType<AgentToolReturned>(events[1]).Failed);
        Assert.DoesNotContain(events, e => e is AgentRefused);
    }

    [Theory]
    [InlineData("""{"type":"something_invented_next_year","part":{}}""")]
    [InlineData("""{"type":"text","part":{"type":"text","text":"\n\n"}}""")]
    [InlineData("""[1,2,3]""")]
    public void Produces_nothing_for_a_line_it_has_no_word_for(string line)
    {
        // opencode adding a field, or a kind, must never stop a run.
        Assert.Empty(new OpencodeEventReader(Model).Translate(JsonNode.Parse(line)));
    }

    private static IReadOnlyList<AgentEvent> Replay(string recording)
    {
        var reader = new OpencodeEventReader(Model);
        var path = Path.Combine(AppContext.BaseDirectory, "Recordings", recording);

        // One reader over the whole stream, because opencode keeps its closing words in the reader
        // until the final step-finish rather than naming them in a result line of their own.
        return
        [
            .. File.ReadAllLines(path)
                .Where(line => line.Trim().Length > 0)
                .SelectMany(line => reader.Translate(JsonNode.Parse(line))),
        ];
    }
}
