using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Processes;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

/// <summary>
/// The translation from opencode's own JSON into this project's words, checked against a real run
/// rather than against an imagined one.
/// </summary>
/// <remarks>
/// Three recordings. <c>opencode-one-real-run.jsonl</c> is from opencode 1.18.31 (2026-09-18) and
/// <c>opencode2-one-real-run.jsonl</c> from opencode 2.1.4 run with <c>--standalone</c> under this
/// tool's deny rules (2026-10-27); each was asked to run a git command and then an echo, so each
/// holds every shape that matters: a denied command, a command that ran, and the closing words. The
/// opencode 2 one has no closing step-finish. <c>opencode2-final-step-start-lost.jsonl</c> is a
/// shorter opencode 2.1.4 run (a question answered after one tool call) that lost the start of its
/// last step. None holds a machine path; the first two are kept verbatim, the third was written
/// out again by the reader's own parser. Testing against a recording rather than hand-written JSON
/// is the point, as it is for <see cref="AgentEventReaderTests"/>.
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

    // A turn that ends in a stop, and a second turn ten minutes later, which is what an agent that
    // paused to wait for a background job and was woken again looks like.

    private const string WaitingForTheSuites =
        """{"type":"text","timestamp":1793075286000,"sessionID":"ses_a","part":{"type":"text","text":"waiting for the suites"}}""";

    private const string FirstStop =
        """{"type":"step_finish","timestamp":1793075287000,"sessionID":"ses_a","part":{"type":"step-finish","reason":"stop","cost":0.25,"tokens":{"input":100,"output":10}}}""";

    private const string WokenStep =
        """{"type":"step_start","timestamp":1793075887000,"sessionID":"ses_a","part":{"type":"step-start"}}""";

    private const string AllSuitesDone =
        """{"type":"text","timestamp":1793075888000,"sessionID":"ses_a","part":{"type":"text","text":"all suites done"}}""";

    private const string PressesAButton =
        """{"type":"tool_use","timestamp":1793075888000,"sessionID":"ses_a","part":{"type":"tool","tool":"submit_check","state":{"status":"completed","input":{"verdict":"PASS"},"output":"recorded"}}}""";

    private const string SecondStop =
        """{"type":"step_finish","timestamp":1793075889000,"sessionID":"ses_a","part":{"type":"step-finish","reason":"stop","cost":0.5,"tokens":{"input":200,"output":20}}}""";

    public static TheoryData<string[], string> WhatTheWokenTurnDoes => new()
    {
        { [WokenStep, AllSuitesDone], "all suites done" },
        { [WokenStep, PressesAButton], "waiting for the suites" },
    };

    [Theory]
    [MemberData(nameof(WhatTheWokenTurnDoes))]
    public void Translate_SecondStopAfterTheFirst_FinishesAgainWithTheTotalsSoFar(string[] woken, string text)
    {
        // The step's account is the last finish, so the second must hold both turns' totals; the
        // first holds the first turn alone.
        var reader = new OpencodeEventReader(Model);

        var finishes = Feed(reader, [FirstStep, WaitingForTheSuites, FirstStop, .. woken, SecondStop])
            .OfType<AgentRunFinished>()
            .ToList();

        finishes.Count.ShouldBe(2);

        finishes[0].Text.ShouldBe("waiting for the suites");
        finishes[0].SizeInDollars.ShouldBe(0.25m);

        finishes[1].Text.ShouldBe(text);
        finishes[1].SizeInDollars.ShouldBe(0.75m);
        finishes[1].Usage.ShouldNotBeNull().InputTokens.ShouldBe(300);
        finishes[1].Turns.ShouldBe(2);
        finishes[1].Duration.ShouldBe(TimeSpan.FromMilliseconds(TimestampOf(SecondStop) - TimestampOf(FirstStep)));
    }

    // The first row is from a second real opencode 1 run, captured the same day through the same
    // agent definition. The second is a real opencode 2.1.4 run of a command that exits 3, captured
    // on 2026-10-27. Both are kept verbatim apart from the ids, which were shortened, and the fields
    // that do not matter here, which were left out.

    [Theory]
    [InlineData(
        """{"type":"tool_use","timestamp":1789749130279,"sessionID":"ses_f4aa","part":{"type":"tool","tool":"bash","callID":"call_7127","state":{"status":"completed","input":{"command":"dotnet build nothing-here.csproj"},"output":"MSBUILD : error MSB1009: Project file does not exist.\r\nSwitch: nothing-here.csproj\r\n","metadata":{"output":"MSBUILD : error MSB1009: Project file does not exist.\r\nSwitch: nothing-here.csproj\r\n","exit":1,"truncated":false},"title":"dotnet build nothing-here.csproj"}}}""",
        "MSB1009")]
    [InlineData(
        """{"type":"tool_use","timestamp":1793076253469,"sessionID":"ses_a","part":{"type":"tool","tool":"shell","state":{"status":"completed","input":{"command":"node -e \"process.exit(3)\""},"output":"(no output)","title":"shell","metadata":{"metadata":{"status":"completed","truncated":false,"exit":3},"content":[{"type":"text","text":"(no output)"},{"type":"text","text":"Exited with code 3"}],"providerCall":{"executed":false},"providerResult":{"executed":false}},"time":{"start":1793076253261,"end":1793076253469}}}}""",
        "no output")]
    public void Translate_CommandExitedNonZero_ReturnsFailed(string line, string output)
    {
        // opencode calls this "completed": the command ran. Only the exit code beside the output
        // says the build failed, and a check that read this as a pass would pass a broken build.
        // opencode 1 keeps the code in the state's metadata, opencode 2 one level deeper.
        var events = new OpencodeEventReader(Model).Translate(JsonNode.Parse(line));

        var returned = events.OfType<AgentToolReturned>().ShouldHaveSingleItem();
        returned.Failed.ShouldBeTrue();
        returned.Summary.ShouldContain(output, Case.Sensitive);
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

    [Theory]
    [InlineData("Access denied: lint rule no-unused-vars failed")]
    [InlineData("EACCES: permission denied, open 'a.txt'")]
    public void Translate_ErrorMentionsDenialInOtherWords_ReportsFailureNotRefusal(string error)
    {
        // Words like "rule" and "denied" belong to ordinary failures too. Only opencode's own
        // sentences mean the central rule stepped in: opencode 1's "...a rule which prevents you..."
        // and opencode 2's "Permission denied: shell", which is matched at the start of the message.
        var line = """
            {"type":"tool_use","part":{"type":"tool","tool":"write",
             "state":{"status":"error","input":{"filePath":"src/a.ts"},"error":"ERROR"}}}
            """.Replace("ERROR", error);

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
    public void Translate_ErrorLineWithTheMessageInTheError_ReportsThatSentence()
    {
        // opencode 2 writes the sentence in error.message, with a kind beside it instead of a name.
        var line = """
            {"type":"error","timestamp":1793074771583,"sessionID":"ses_a","error":{"type":"provider.no-route","message":"Model unavailable: nosuch/model"}}
            """;

        var trouble = new OpencodeEventReader(Model).Translate(JsonNode.Parse(line))
            .ShouldHaveSingleItem()
            .ShouldBeOfType<AgentTrouble>();

        trouble.Reason.ShouldBe("Model unavailable: nosuch/model");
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

    [Fact]
    public void Translate_Opencode2DeniedCommand_ReportsRefusalNotFailure()
    {
        // opencode 2 words a denial as "Permission denied: shell" and never mentions a rule. The
        // recording asks for git twice, which the deny list refuses both times.
        var refusals = Replay("opencode2-one-real-run.jsonl").OfType<AgentRefused>().ToList();

        refusals.Count.ShouldBe(2);
        refusals.ShouldAllBe(refused => refused.Reason == "Permission denied: shell");
    }

    [Fact]
    public void Closing_Opencode2RunEndedAfterItsAnswer_FinishesTheRunWithWhatWasSeen()
    {
        // opencode 2 sends no closing step-finish, so the run is finished by the process ending.
        var lines = RecordingLines("opencode2-one-real-run.jsonl");
        var reader = new OpencodeEventReader(Model);

        Feed(reader, lines);

        var finished = reader.Closing(ExitedCleanly).ShouldNotBeNull();

        finished.Outcome.ShouldBe(AgentOutcome.Succeeded);
        finished.Text.ShouldContain("OKMARKER");
        finished.SessionId.ShouldNotBeNullOrWhiteSpace();

        // Measured to the last line, not to the clock when the process ended.
        finished.Duration.ShouldBe(TimeSpan.FromMilliseconds(TimestampOf(lines[^1]) - TimestampOf(lines[0])));

        // Four steps started; only the three that sent a closing record were priced.
        finished.Turns.ShouldBe(4);
        finished.SizeInDollars.ShouldNotBeNull().ShouldBeGreaterThan(0m);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void Closing_LastStepSaysNothing_FinishesTheRun(int lines)
    {
        // The recording's first lines: a step, its denied git command, the step's end wanting its
        // tool results, and, in the second row, the next step opening. A judge told to press its
        // button and not to write anything ends the same way, and opencode 2 sometimes loses the
        // step_start, so how the stream ends cannot tell a silent last step from a cut-off one.
        // The exit code and the lack of an error line are what count.
        var reader = new OpencodeEventReader(Model);

        Feed(reader, RecordingLines("opencode2-one-real-run.jsonl").Take(lines));

        reader.Closing(ExitedCleanly).ShouldNotBeNull().Outcome.ShouldBe(AgentOutcome.Succeeded);
    }

    [Fact]
    public void Closing_FinalStepStartNeverArrived_FinishesTheRunWithItsText()
    {
        // A real opencode 2 run (about one in eight of the same job): a step, a tool call, the
        // step's end wanting its tool results, then the answer, with no step_start before it. When
        // the session goes idle opencode stops reading its live events and prints what it had not
        // yet printed from a catch-up pass, which never prints a step_start or a step_finish; the
        // answer's part id ends in _text-0, the catch-up pass's own form. Written out again by the
        // reader's own parser when it was captured.
        var reader = new OpencodeEventReader(Model);

        Feed(reader, RecordingLines("opencode2-final-step-start-lost.jsonl"));

        var finished = reader.Closing(ExitedCleanly).ShouldNotBeNull();

        finished.Outcome.ShouldBe(AgentOutcome.Succeeded);
        finished.Text.ShouldBe("NONE");
    }

    [Fact]
    public void Closing_AnswerWasCutOff_ReturnsNothing()
    {
        // A last reported step end that was for any reason but a settled answer or a tool call, such
        // as running out of length, with nothing from the model after it, is not a finished run even
        // though it said something. Only a step end that arrived live can be seen.
        var reader = new OpencodeEventReader(Model);

        Feed(reader,
        [
            """{"type":"step_start","timestamp":1793075285000,"sessionID":"ses_a","part":{"type":"step-start"}}""",
            """{"type":"text","timestamp":1793075286000,"sessionID":"ses_a","part":{"type":"text","text":"half an ans"}}""",
            """{"type":"step_finish","timestamp":1793075287000,"sessionID":"ses_a","part":{"type":"step-finish","reason":"length"}}""",
        ]);

        reader.Closing(ExitedCleanly).ShouldBeNull();
    }

    private const string FirstStep =
        """{"type":"step_start","timestamp":1793075285000,"sessionID":"ses_a","part":{"type":"step-start"}}""";

    private const string HalfAnAnswer =
        """{"type":"text","timestamp":1793075286000,"sessionID":"ses_a","part":{"type":"text","text":"half an ans"}}""";

    private const string CutOffByLength =
        """{"type":"step_finish","timestamp":1793075287000,"sessionID":"ses_a","part":{"type":"step-finish","reason":"length"}}""";

    public static TheoryData<string[], string> WhatTheModelDoesAfterBeingCutOff => new()
    {
        {
            [
                """{"type":"step_start","timestamp":1793075288000,"sessionID":"ses_a","part":{"type":"step-start"}}""",
                """{"type":"text","timestamp":1793075289000,"sessionID":"ses_a","part":{"type":"text","text":"the rest of the answer"}}""",
            ],
            "the rest of the answer"
        },
        {
            [
                """{"type":"text","timestamp":1793075289000,"sessionID":"ses_a","part":{"type":"text","text":"the rest of the answer"}}""",
            ],
            "the rest of the answer"
        },
        {
            [
                """{"type":"step_start","timestamp":1793075288000,"sessionID":"ses_a","part":{"type":"step-start"}}""",
            ],
            "half an ans"
        },
        {
            [
                """{"type":"reasoning","timestamp":1793075288000,"sessionID":"ses_a","part":{"type":"reasoning","text":"where was I"}}""",
            ],
            "half an ans"
        },
    };

    [Theory]
    [MemberData(nameof(WhatTheModelDoesAfterBeingCutOff))]
    public void Closing_ModelWentOnAfterBeingCutOff_FinishesTheRun(string[] afterwards, string text)
    {
        // As read from opencode 2's program, running out of length does not end a run: it opens
        // another step to carry on. The next step's start is sometimes lost, so what the model
        // does is enough to show the run went on: a step starting, words, or thinking. opencode 2
        // writes thinking only when asked to, which this tool does not, so that row guards input
        // nobody produces today.
        var reader = new OpencodeEventReader(Model);

        Feed(reader, [FirstStep, HalfAnAnswer, CutOffByLength, .. afterwards]);

        reader.Closing(ExitedCleanly).ShouldNotBeNull().Text.ShouldBe(text);
    }

    public static TheoryData<string[], string, int> WhatTheModelDoesAfterAStop => new()
    {
        { [AllSuitesDone], "all suites done", 1 },
        { [WokenStep, AllSuitesDone], "all suites done", 2 },
        { [WokenStep], "waiting for the suites", 2 },
    };

    [Theory]
    [MemberData(nameof(WhatTheModelDoesAfterAStop))]
    public void Closing_ModelWentOnAfterAStop_FinishesAgainWithWhatItSaidLast(string[] afterwards, string text, int turns)
    {
        // opencode 2 often ends a woken run without another stop, and sometimes loses the
        // step_start too, so a step starting, words or thinking after the stop is what shows the run
        // went on.
        var reader = new OpencodeEventReader(Model);

        Feed(reader, [FirstStep, WaitingForTheSuites, FirstStop, .. afterwards]);

        var finished = reader.Closing(ExitedCleanly).ShouldNotBeNull();

        finished.Text.ShouldBe(text);
        finished.Turns.ShouldBe(turns);
    }

    [Fact]
    public void Closing_BlankTextAfterBeingCutOff_ReturnsNothing()
    {
        // Text of only white space says nothing, so it does not show the run went on.
        var reader = new OpencodeEventReader(Model);

        Feed(reader,
        [
            """{"type":"step_start","timestamp":1793075285000,"sessionID":"ses_a","part":{"type":"step-start"}}""",
            """{"type":"text","timestamp":1793075286000,"sessionID":"ses_a","part":{"type":"text","text":"half an ans"}}""",
            """{"type":"step_finish","timestamp":1793075287000,"sessionID":"ses_a","part":{"type":"step-finish","reason":"length"}}""",
            """{"type":"text","timestamp":1793075288000,"sessionID":"ses_a","part":{"type":"text","text":"\n\n"}}""",
        ]);

        reader.Closing(ExitedCleanly).ShouldBeNull();
    }

    [Fact]
    public void Closing_NoStepEverStarted_ReturnsNothing()
    {
        // Exit 0 with nothing on the wire is not a run that finished.
        new OpencodeEventReader(Model).Closing(ExitedCleanly).ShouldBeNull();
    }

    [Fact]
    public void Closing_ProcessExitedWithAnError_ReturnsNothing()
    {
        var reader = new OpencodeEventReader(Model);

        Feed(reader, RecordingLines("opencode2-one-real-run.jsonl"));

        reader.Closing(new ProcessEnded(ProcessOutcome.Exited, 1, "", TimeSpan.Zero)).ShouldBeNull();
    }

    [Fact]
    public void Closing_ErrorLineSeen_ReturnsNothing()
    {
        // opencode reports a provider failure as a line of its own and may still exit 0.
        var reader = new OpencodeEventReader(Model);

        Feed(reader, RecordingLines("opencode2-one-real-run.jsonl"));
        Feed(reader, ["""{"type":"error","error":{"type":"provider.no-route","message":"Model unavailable: x"}}"""]);

        reader.Closing(ExitedCleanly).ShouldBeNull();
    }

    [Fact]
    public void Closing_StopAlreadyReported_ReturnsNothing()
    {
        // opencode 1 does send it, and a run is finished once.
        var reader = new OpencodeEventReader(Model);

        Feed(reader, RecordingLines("opencode-one-real-run.jsonl"));

        reader.Closing(ExitedCleanly).ShouldBeNull();
    }

    private static readonly ProcessEnded ExitedCleanly = new(ProcessOutcome.Exited, 0, "", TimeSpan.Zero);

    private static IReadOnlyList<AgentEvent> Replay(string recording)
    {
        var reader = new OpencodeEventReader(Model);

        // One reader over the whole stream, because the reader keeps the closing words and the
        // totals until the run ends rather than opencode naming them in a result line of its own.
        return Feed(reader, RecordingLines(recording));
    }

    private static string[] RecordingLines(string recording) =>
        [.. File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Recordings", recording))
            .Where(line => line.Trim().Length > 0)];

    private static long TimestampOf(string line) => JsonNode.Parse(line)!["timestamp"]!.GetValue<long>();

    private static IReadOnlyList<AgentEvent> Feed(OpencodeEventReader reader, IEnumerable<string> lines) =>
        [.. lines.SelectMany(line => reader.Translate(JsonNode.Parse(line)))];
}
