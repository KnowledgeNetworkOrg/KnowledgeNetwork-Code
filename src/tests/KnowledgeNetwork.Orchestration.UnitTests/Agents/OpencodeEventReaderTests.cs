using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Agents;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Agents;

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
    public void Translate_RealRun_StartsOnceWithModelAndSession()
    {
        // opencode opens several steps over one run, so only the first may count as the run starting.
        var started = RealRun.OfType<AgentRunStarted>().ShouldHaveSingleItem();

        started.Model.ShouldBe(Model);
        started.SessionId.ShouldNotBeNullOrWhiteSpace();

        // opencode does not announce its loaded tools on the wire, so this is the reader's own zero.
        started.ToolCount.ShouldBe(0);
    }

    [Fact]
    public void Translate_DeniedCommand_ReportsRefusalNotTrouble()
    {
        // The central rule, arriving in opencode's own words. Anything that reported this as an
        // error would show a person a broken run when nothing is broken.
        var refused = RealRun.OfType<AgentRefused>().ShouldHaveSingleItem();

        refused.Reason.ShouldContain("prevents", Case.Insensitive);

        RealRun.OfType<AgentTrouble>().ShouldBeEmpty();
    }

    [Fact]
    public void Translate_ToolUse_CarriesCommandNotOnlyName()
    {
        var used = RealRun.OfType<AgentUsedTool>().ToList();

        used.ShouldContain(u => u.Tool == "bash" && u.Summary == "git status");
        used.ShouldContain(u => u.Tool == "bash" && u.Summary == "echo OKMARKER");
    }

    [Fact]
    public void Translate_CommandRan_ReturnsNotFailed()
    {
        // A denied call is reported as a refusal only, never also as a tool result — the refusal is
        // the whole account of it. So the only tool result here is the echo that ran.
        var returned = RealRun.OfType<AgentToolReturned>().ShouldHaveSingleItem();

        returned.Failed.ShouldBeFalse();
        returned.Summary.ShouldContain("OKMARKER", Case.Sensitive);
    }

    [Fact]
    public void Translate_RealRun_EndsWithOneFinishedEvent()
    {
        var finished = RealRun.OfType<AgentRunFinished>().ShouldHaveSingleItem();

        finished.Outcome.ShouldBe(AgentOutcome.Succeeded);
        finished.Duration.ShouldBeGreaterThan(TimeSpan.Zero);
        finished.Text.ShouldContain("git status", Case.Sensitive);
        finished.Text.ShouldContain("OKMARKER", Case.Sensitive);

        // opencode prices each step on its own, so the run's cost is the sum of both steps — the
        // last step alone came to under a fifth of it.
        finished.SizeInDollars.ShouldBe(0.0016548m + 0.000374108m);

        // Two calls to the model, one per step: a turn, in the sense Claude Code counts them.
        finished.Turns.ShouldBe(2);
        finished.SessionId.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Translate_RealRun_SumsTheTokensOfEveryStep()
    {
        // Each opencode step counts its own tokens, so the last step alone is a fraction (#202).
        var finished = RealRun.OfType<AgentRunFinished>().ShouldHaveSingleItem();

        var usage = finished.Usage.ShouldBeOfType<AgentUsage>();

        usage.InputTokens.ShouldBe(11846);
        usage.OutputTokens.ShouldBe(130);
        usage.CacheReadTokens.ShouldBe(11621);
        usage.CacheWriteTokens.ShouldBe(0);
        usage.ReasoningTokens.ShouldBe(31);
        usage.ModelTime.ShouldBeNull();
    }

    [Fact]
    public void Translate_StepsWithoutTokens_LeavesUsageEmpty()
    {
        // An object of zeroes would read as a step that spent nothing.
        var reader = new OpencodeEventReader(Model);

        reader.Translate(JsonNode.Parse("""{"type":"step_start","timestamp":1,"sessionID":"ses_a"}"""));

        var line = """
            {"type":"step_finish","timestamp":2,"sessionID":"ses_a","part":{"type":"step-finish","reason":"stop","cost":0.01}}
            """;

        var finished = reader.Translate(JsonNode.Parse(line))
            .ShouldHaveSingleItem()
            .ShouldBeOfType<AgentRunFinished>();

        finished.Usage.ShouldBeNull();
    }

    // The next two lines are from a second real run, captured the same day through the same agent
    // definition, and kept verbatim apart from the ids, which were shortened.

    [Fact]
    public void Translate_CommandExitedNonZero_ReturnsFailed()
    {
        // opencode calls this "completed": the command ran. Only the exit code beside the output
        // says the build failed, and a check that read this as a pass would pass a broken build.
        var line = """
            {"type":"tool_use","timestamp":1789749130279,"sessionID":"ses_f4aa","part":{"type":"tool","tool":"bash","callID":"call_7127","state":{"status":"completed","input":{"command":"dotnet build nothing-here.csproj"},"output":"MSBUILD : error MSB1009: Project file does not exist.\r\nSwitch: nothing-here.csproj\r\n","metadata":{"output":"MSBUILD : error MSB1009: Project file does not exist.\r\nSwitch: nothing-here.csproj\r\n","exit":1,"truncated":false},"title":"dotnet build nothing-here.csproj"}}}
            """;

        var events = new OpencodeEventReader(Model).Translate(JsonNode.Parse(line));

        var returned = events.OfType<AgentToolReturned>().ShouldHaveSingleItem();
        returned.Failed.ShouldBeTrue();
        returned.Summary.ShouldContain("MSB1009", Case.Sensitive);
        events.ShouldNotContain(e => e is AgentRefused);
    }

    [Fact]
    public void Translate_GitBehindAnotherCommand_ReportsRefusal()
    {
        var line = """
            {"type":"tool_use","timestamp":1789749131353,"sessionID":"ses_f4aa","part":{"type":"tool","tool":"bash","callID":"call_9f75","state":{"status":"error","input":{"command":"cd . && git status ."},"error":"The user has specified a rule which prevents you from using this specific tool call. Here are some of the relevant rules [{\"permission\":\"bash\",\"pattern\":\"git *\",\"action\":\"deny\"}]"}}}
            """;

        var events = new OpencodeEventReader(Model).Translate(JsonNode.Parse(line));

        events[0].ShouldBeOfType<AgentUsedTool>().Summary.ShouldBe("cd . && git status .");
        events.Skip(1).ShouldHaveSingleItem().ShouldBeOfType<AgentRefused>();
    }

    [Fact]
    public void Translate_ErrorMentionsRule_ReportsFailureNotRefusal()
    {
        // Words like "rule" and "denied" belong to ordinary failures too. Only opencode's own
        // sentence means the central rule stepped in.
        var line = """
            {"type":"tool_use","part":{"type":"tool","tool":"write",
             "state":{"status":"error","input":{"filePath":"src/a.ts"},"error":"Access denied: lint rule no-unused-vars failed"}}}
            """;

        var events = new OpencodeEventReader(Model).Translate(JsonNode.Parse(line));

        events.ShouldNotContain(e => e is AgentRefused);
        events.OfType<AgentToolReturned>().ShouldHaveSingleItem().Failed.ShouldBeTrue();
    }

    [Fact]
    public void Translate_ToolError_ReportsFailureNotRefusal()
    {
        var line = """
            {"type":"tool_use","part":{"type":"tool","tool":"bash",
             "state":{"status":"error","input":{"command":"dotnet test"},"error":"the build did not compile"}}}
            """;

        var events = new OpencodeEventReader(Model).Translate(JsonNode.Parse(line));

        events.Count.ShouldBe(2);
        events[0].ShouldBeOfType<AgentUsedTool>();
        events[1].ShouldBeOfType<AgentToolReturned>().Failed.ShouldBeTrue();
        events.ShouldNotContain(e => e is AgentRefused);
    }

    [Fact]
    public void Translate_ErrorLine_ReportsProvidersSentence()
    {
        // opencode writes its reason inside error.data, not at the top of the line, and then
        // exits silently.
        var line = """
            {"type":"error","timestamp":1789749130279,"sessionID":"ses_a","error":{"name":"ContentFilterError","data":{"message":"The response was blocked by the provider's content filter"}}}
            """;

        var trouble = new OpencodeEventReader(Model).Translate(JsonNode.Parse(line))
            .ShouldHaveSingleItem()
            .ShouldBeOfType<AgentTrouble>();

        trouble.Reason.ShouldBe("The response was blocked by the provider's content filter");
    }

    [Fact]
    public void Translate_ErrorLineWithoutMessage_ReportsTheErrorsName()
    {
        // The name is what opencode itself prints in text mode when it has no sentence.
        var line = """
            {"type":"error","timestamp":1789749130279,"sessionID":"ses_a","error":{"name":"ProviderUnavailable"}}
            """;

        var trouble = new OpencodeEventReader(Model).Translate(JsonNode.Parse(line))
            .ShouldHaveSingleItem()
            .ShouldBeOfType<AgentTrouble>();

        trouble.Reason.ShouldBe("ProviderUnavailable");
    }

    [Fact]
    public void Translate_ErrorLineWithBlankMessage_ReportsTheErrorsName()
    {
        // An empty sentence must not hide the name opencode did provide.
        var line = """
            {"type":"error","timestamp":1789749130279,"sessionID":"ses_a","error":{"name":"ProviderUnavailable","data":{"message":""}}}
            """;

        var trouble = new OpencodeEventReader(Model).Translate(JsonNode.Parse(line))
            .ShouldHaveSingleItem()
            .ShouldBeOfType<AgentTrouble>();

        trouble.Reason.ShouldBe("ProviderUnavailable");
    }

    [Theory]
    [InlineData("""{"type":"something_invented_next_year","part":{}}""")]
    [InlineData("""{"type":"text","part":{"type":"text","text":"\n\n"}}""")]
    [InlineData("""[1,2,3]""")]
    public void Translate_UnknownLine_ProducesNothing(string line)
    {
        // opencode adding a field, or a kind, must never stop a run.
        new OpencodeEventReader(Model).Translate(JsonNode.Parse(line)).ShouldBeEmpty();
    }

    [Fact]
    public void Translate_FinishedWithoutItsOwnTime_MeasuresAgainstTheReadersClock()
    {
        // An opencode event that carries no time of its own falls back to the reader's clock, so a
        // test can fix the duration a run reports rather than watch the machine's clock go round.
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var reader = new OpencodeEventReader(Model, time);
        var startedAt = time.GetUtcNow().AddSeconds(-3).ToUnixTimeMilliseconds();

        reader.Translate(JsonNode.Parse($$"""{"type":"step_start","timestamp":{{startedAt}},"sessionID":"ses_a"}"""));

        var finished = reader.Translate(JsonNode.Parse(
                """{"type":"step_finish","sessionID":"ses_a","part":{"type":"step-finish","reason":"stop"}}"""))
            .ShouldHaveSingleItem()
            .ShouldBeOfType<AgentRunFinished>();

        finished.Duration.ShouldBe(TimeSpan.FromSeconds(3));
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
