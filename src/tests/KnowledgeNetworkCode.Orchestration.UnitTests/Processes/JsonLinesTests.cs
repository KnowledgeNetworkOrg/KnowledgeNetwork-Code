using KnowledgeNetworkCode.Orchestration.Processes;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Processes;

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

        var parsed = result.ShouldHaveSingleItem().ShouldBeOfType<JsonOutputLine>();

        ((string?)parsed.Json["type"]).ShouldBe("assistant");

        // The raw text is kept: a log that can only show what parsing made of a line cannot help
        // anyone work out why parsing made the wrong thing of it.
        parsed.Text.ShouldBe(text);
    }

    [Fact]
    public async Task AsJsonLines_NotJson_ReportsMalformedWithReason()
    {
        var result = await Classify([new ProcessOutputLine("not json at all")]);

        var malformed = result.ShouldHaveSingleItem().ShouldBeOfType<MalformedOutputLine>();

        malformed.Text.ShouldBe("not json at all");
        malformed.Reason.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task AsJsonLines_LineCutInHalf_ReportsMalformed()
    {
        // Reported rather than guessed at: half a record is not an event anybody sent.
        var result = await Classify([new ProcessOutputLine("""{"type":"assistant","te""")]);

        result.ShouldHaveSingleItem().ShouldBeOfType<MalformedOutputLine>();
    }

    [Fact]
    public async Task AsJsonLines_LiteralNull_ReportsMalformed()
    {
        // Valid JSON, and nothing a run could act on.
        var result = await Classify([new ProcessOutputLine("null")]);

        var malformed = result.ShouldHaveSingleItem().ShouldBeOfType<MalformedOutputLine>();
        malformed.Reason.ShouldContain("null", Case.Sensitive);
    }

    [Fact]
    public async Task AsJsonLines_MalformedLine_IsStillOutputLine()
    {
        // So a caller that only knows about output lines is never silently missing one.
        var result = await Classify([new ProcessOutputLine("not json at all")]);

        result.ShouldHaveSingleItem().ShouldBeAssignableTo<ProcessOutputLine>();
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

        result.ShouldBe(source);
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
