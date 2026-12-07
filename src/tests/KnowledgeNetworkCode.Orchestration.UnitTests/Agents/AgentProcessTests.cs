using System.Text.Json.Nodes;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Processes;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

/// <summary>
/// The shared loop that turns a process's stream into events, and the version probe beside it.
/// </summary>
public sealed class AgentProcessTests
{
    /// <summary>Any launch will do: nothing here starts a process, so only the stream matters.</summary>
    private static readonly StreamingProcessRequest Launch = new()
    {
        FileName = "claude",
        Arguments = ["-p"],
    };

    [Fact]
    public async Task StreamAsync_StreamTimesOut_FinishesTimedOut()
    {
        // A process that outlived its limit ends as a timed-out finish, not a failed one.
        var processes = new ScriptedStreamingProcessRunner(
            new ProcessEnded(ProcessOutcome.TimedOut, null, "", TimeSpan.FromSeconds(5)));

        var events = await CollectAsync(processes, _ => []);

        events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>().Outcome.ShouldBe(AgentOutcome.TimedOut);
    }

    [Fact]
    public async Task StreamAsync_ExitWithoutFinish_FinishesFailed()
    {
        // It died without a closing record, so standard error is the only account of why.
        var processes = new ScriptedStreamingProcessRunner(
            new ProcessEnded(ProcessOutcome.Exited, 1, "the agent crashed", TimeSpan.Zero));

        var events = await CollectAsync(processes, _ => []);

        var finished = events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>();

        finished.Outcome.ShouldBe(AgentOutcome.Failed);
        finished.Text.ShouldBe("the agent crashed");
    }

    [Fact]
    public async Task StreamAsync_ExitSilentlyWithoutFinish_NamesTheExitCode()
    {
        // An agent that dies saying nothing still leaves the board a reason: its exit code.
        var processes = new ScriptedStreamingProcessRunner(
            new ProcessEnded(ProcessOutcome.Exited, 3, "", TimeSpan.Zero));

        var events = await CollectAsync(processes, _ => []);

        var finished = events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>();

        finished.Outcome.ShouldBe(AgentOutcome.Failed);
        finished.Text.ShouldBe("The agent stopped without finishing (exit code 3).");
    }

    [Fact]
    public async Task StreamAsync_TroubleThenExitSilentlyWithoutFinish_NamesTheTroublesReason()
    {
        // The provider's sentence reached the stream before the agent died, so the board shows it
        // rather than the bare exit code.
        var processes = new ScriptedStreamingProcessRunner(
            new ProcessOutputLine("""{"trouble":true}"""),
            new ProcessEnded(ProcessOutcome.Exited, 1, "", TimeSpan.Zero));

        var events = await CollectAsync(processes, Trouble);

        var finished = events.OfType<AgentRunFinished>().ShouldHaveSingleItem();

        finished.Outcome.ShouldBe(AgentOutcome.Failed);
        finished.Text.ShouldBe(
            "The agent stopped: The response was blocked by the provider's content filter (exit code 1).");
    }

    [Fact]
    public async Task StreamAsync_TroubleThenExitWithStandardError_PrefersTheStandardError()
    {
        // Standard error is the program's own account and wins over anything it said on the wire.
        var processes = new ScriptedStreamingProcessRunner(
            new ProcessOutputLine("""{"trouble":true}"""),
            new ProcessEnded(ProcessOutcome.Exited, 1, "the agent crashed", TimeSpan.Zero));

        var events = await CollectAsync(processes, Trouble);

        var finished = events.OfType<AgentRunFinished>().ShouldHaveSingleItem();

        finished.Text.ShouldBe("the agent crashed");
    }

    [Fact]
    public async Task StreamAsync_LineDoesNotParse_ReportsTrouble()
    {
        // A dropped line is indistinguishable from one never written, so it is reported instead.
        var processes = new ScriptedStreamingProcessRunner(
            new ProcessOutputLine("this is not json"),
            new ProcessEnded(ProcessOutcome.Exited, 0, "", TimeSpan.Zero));

        var events = await CollectAsync(processes, _ => []);

        events[0].ShouldBeOfType<AgentTrouble>().Reason.ShouldContain("did not parse", Case.Sensitive);
    }

    [Fact]
    public async Task StreamAsync_ExitAfterFinish_AddsNoSecondFinish()
    {
        // The closing record is the whole account of the run; a clean exit after it adds nothing.
        var processes = new ScriptedStreamingProcessRunner(
            new ProcessOutputLine("""{"done":true}"""),
            new ProcessEnded(ProcessOutcome.Exited, 0, "", TimeSpan.Zero));

        var events = await CollectAsync(processes, Finishing);

        events.OfType<AgentRunFinished>().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task StreamAsync_TimeoutAfterFinish_StillReportsTimedOut()
    {
        // The time limit beats anything the agent said on its way out, so a finish already seen
        // does not stop a time-out being reported.
        var processes = new ScriptedStreamingProcessRunner(
            new ProcessOutputLine("""{"done":true}"""),
            new ProcessEnded(ProcessOutcome.TimedOut, null, "", TimeSpan.FromSeconds(5)));

        var events = await CollectAsync(processes, Finishing);

        events.OfType<AgentRunFinished>().Last().Outcome.ShouldBe(AgentOutcome.TimedOut);
    }

    [Fact]
    public async Task StreamAsync_ErrorLine_ReportsTrouble()
    {
        // Standard error is the program failing, not the agent talking, and reaches the board so.
        var processes = new ScriptedStreamingProcessRunner(
            new ProcessErrorLine("claude: command not found"),
            new ProcessEnded(ProcessOutcome.Exited, 0, "", TimeSpan.Zero));

        var events = await CollectAsync(processes, _ => []);

        events[0].ShouldBeOfType<AgentTrouble>().Reason.ShouldBe("claude: command not found");
    }

    [Theory]
    [InlineData("2.1.265 (Claude Code)", "agent 2.1.265")]
    [InlineData("opencode v2.1.4\r\n", "agent 2.1.4")]
    [InlineData("1.18.31\n", "agent 1.18.31")]
    [InlineData("unknown", "agent unknown")]
    public async Task VersionAsync_ProbeAnswers_ReturnsLabelAndTheWordThatLooksLikeAVersion(string answer, string expected)
    {
        // The label and the version are what a step's commit records. opencode 2 puts its own name
        // first and a v before the number; with no word that looks like a version, the first word
        // is the best there is.
        var processes = new PretendProcesses()
            .Answers("agent", new ProcessResult(0, answer, ""));

        var description = await AgentProcess.VersionAsync(
            processes, "agent", "agent", NullLogger.Instance);

        description.ShouldBe(expected);

        var asked = processes.Requests.ShouldHaveSingleItem();
        asked.Arguments.ShouldBe(["--version"]);
        asked.Timeout.ShouldBe(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task VersionAsync_ProbeFails_ReturnsLabel()
    {
        // A missing CLI must not fail the run; the description just arrives without a number.
        var processes = new PretendProcesses().CannotStart("claude");

        var description = await AgentProcess.VersionAsync(
            processes, "claude", "claude-code", NullLogger.Instance);

        description.ShouldBe("claude-code");
    }

    [Fact]
    public async Task StreamAsync_ExitWithoutFinishAndTheReaderCloses_YieldsItsRecord()
    {
        // A reader that knows its agent ends a good run without a closing record of its own.
        var closing = new AgentRunFinished(AgentOutcome.Succeeded, "said it", TimeSpan.FromSeconds(2), 1, null, "ses");
        var processes = new ScriptedStreamingProcessRunner(
            new ProcessEnded(ProcessOutcome.Exited, 0, "", TimeSpan.Zero));

        var events = await CollectAsync(processes, _ => [], ended => ended.Succeeded ? closing : null);

        events.ShouldHaveSingleItem().ShouldBe(closing);
    }

    [Fact]
    public async Task StreamAsync_ExitWithoutFinishAndTheReaderDeclines_FinishesFailed()
    {
        var processes = new ScriptedStreamingProcessRunner(
            new ProcessEnded(ProcessOutcome.Exited, 0, "", TimeSpan.Zero));

        var events = await CollectAsync(processes, _ => [], _ => null);

        events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>().Outcome.ShouldBe(AgentOutcome.Failed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StreamAsync_FinishSeenThenCleanExit_AsksTheReaderToClose(bool readerCloses)
    {
        // An agent woken after a closing record may have said more since, which only its reader
        // knows; so the reader is asked even though a finish went by.
        var closing = new AgentRunFinished(AgentOutcome.Succeeded, "said more", TimeSpan.FromSeconds(2), 2, null, "ses");
        var processes = new ScriptedStreamingProcessRunner(
            new ProcessOutputLine("""{"done":true}"""),
            new ProcessEnded(ProcessOutcome.Exited, 0, "", TimeSpan.Zero));
        var asked = false;

        var events = await CollectAsync(processes, Finishing, _ =>
        {
            asked = true;

            return readerCloses ? closing : null;
        });

        asked.ShouldBeTrue();

        var finishes = events.OfType<AgentRunFinished>().ToList();

        finishes.Count.ShouldBe(readerCloses ? 2 : 1);
        events[^1].ShouldBe(readerCloses ? closing : finishes[0]);
    }

    [Fact]
    public async Task StreamAsync_TimeoutWithoutFinish_DoesNotAskTheReaderToClose()
    {
        // The time limit beats anything the reader would say about how the run went.
        var closing = new AgentRunFinished(AgentOutcome.Succeeded, "said it", TimeSpan.FromSeconds(2), 1, null, "ses");
        var processes = new ScriptedStreamingProcessRunner(
            new ProcessEnded(ProcessOutcome.TimedOut, null, "", TimeSpan.FromSeconds(5)));
        var asked = false;

        var events = await CollectAsync(processes, _ => [], _ =>
        {
            asked = true;

            return closing;
        });

        asked.ShouldBeFalse();
        events.ShouldHaveSingleItem().ShouldBeOfType<AgentRunFinished>().Outcome.ShouldBe(AgentOutcome.TimedOut);
    }

    /// <summary>Plays a script through the shared loop and collects what comes out.</summary>
    private static async Task<List<AgentEvent>> CollectAsync(
        ScriptedStreamingProcessRunner processes,
        Func<JsonNode?, IReadOnlyList<AgentEvent>> translate,
        Func<ProcessEnded, AgentRunFinished?>? close = null)
    {
        var events = new List<AgentEvent>();

        await foreach (var next in AgentProcess.StreamAsync(
            processes, Launch, translate, _ => { }, NullLogger.Instance, close))
        {
            events.Add(next);
        }

        return events;
    }

    /// <summary>Stands in for a real reader: any parsed line is a run that has already finished.</summary>
    private static IReadOnlyList<AgentEvent> Finishing(JsonNode? line) =>
        line is null
            ? []
            : [new AgentRunFinished(AgentOutcome.Succeeded, "done", TimeSpan.FromSeconds(1), 1, 0.01m, "ses")];

    /// <summary>Stands in for a reader whose line carries the provider's failure.</summary>
    private static IReadOnlyList<AgentEvent> Trouble(JsonNode? line) =>
        line is null
            ? []
            : [new AgentTrouble("The response was blocked by the provider's content filter")];
}
