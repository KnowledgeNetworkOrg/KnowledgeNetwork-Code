using KnowledgeNetwork.Orchestration.Processes;

namespace KnowledgeNetwork.Orchestration.Tests.Processes;

/// <summary>
/// Turning lines into parsed records, without a process anywhere near it.
/// </summary>
public sealed class JsonLinesTests
{
    [Fact]
    public async Task AsJsonLines_ValidLine_ParsesAndKeepsText()
    {
        const string text = """{"type":"assistant","text":"hello"}""";

        var result = await Classify([new ProcessOutputLine(text)]);

        var parsed = Assert.IsType<JsonOutputLine>(Assert.Single(result));

        Assert.Equal("assistant", (string?)parsed.Json["type"]);

        // The raw text is kept: a log that can only show what parsing made of a line cannot help
        // anyone work out why parsing made the wrong thing of it.
        Assert.Equal(text, parsed.Text);
    }

    [Fact]
    public async Task AsJsonLines_NotJson_ReportsMalformedWithReason()
    {
        var result = await Classify([new ProcessOutputLine("not json at all")]);

        var malformed = Assert.IsType<MalformedOutputLine>(Assert.Single(result));

        Assert.Equal("not json at all", malformed.Text);
        Assert.NotEmpty(malformed.Reason);
    }

    [Fact]
    public async Task AsJsonLines_LineCutInHalf_ReportsMalformed()
    {
        // Reported rather than guessed at: half a record is not an event anybody sent.
        var result = await Classify([new ProcessOutputLine("""{"type":"assistant","te""")]);

        Assert.IsType<MalformedOutputLine>(Assert.Single(result));
    }

    [Fact]
    public async Task AsJsonLines_LiteralNull_ReportsMalformed()
    {
        // Valid JSON, and nothing a run could act on.
        var result = await Classify([new ProcessOutputLine("null")]);

        var malformed = Assert.IsType<MalformedOutputLine>(Assert.Single(result));
        Assert.Contains("null", malformed.Reason);
    }

    [Fact]
    public async Task AsJsonLines_MalformedLine_IsStillOutputLine()
    {
        // So a caller that only knows about output lines is never silently missing one.
        var result = await Classify([new ProcessOutputLine("not json at all")]);

        Assert.IsAssignableFrom<ProcessOutputLine>(Assert.Single(result));
    }

    [Fact]
    public async Task AsJsonLines_OtherEvents_PassesThroughUnchanged()
    {
        // Standard error especially: a program that is failing does not owe anyone valid JSON.
        ProcessEvent[] source =
        [
            new ProcessStarted(42),
            new ProcessErrorLine("a crash, not JSON"),
            new ProcessEnded(ProcessOutcome.Exited, 1, "a crash, not JSON", TimeSpan.FromSeconds(2)),
        ];

        var result = await Classify(source);

        Assert.Equal(source, result);
    }

    private static async Task<List<ProcessEvent>> Classify(IEnumerable<ProcessEvent> events)
    {
        var result = new List<ProcessEvent>();

        await foreach (var next in AsStream(events).AsJsonLines())
        {
            result.Add(next);
        }

        return result;
    }

    private static async IAsyncEnumerable<ProcessEvent> AsStream(IEnumerable<ProcessEvent> events)
    {
        foreach (var next in events)
        {
            yield return next;
        }

        await Task.CompletedTask;
    }
}
