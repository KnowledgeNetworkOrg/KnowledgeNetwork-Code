using System.Runtime.CompilerServices;
using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>
/// An agent that does whatever the test tells it to, including editing the working copy.
/// </summary>
/// <remarks>
/// Standing in for the real agent is the only way to test the rules a step applies to it. What a
/// real agent produces is covered by the recording in <c>AgentEventReaderTests</c>; what the step
/// does with it is covered here.
/// </remarks>
internal sealed class ScriptedAgent(Func<AgentRunRequest, Task<IReadOnlyList<AgentEvent>>> script)
    : IAgentHarness
{
    /// <summary>Every prompt the step runner sent, so a test can check what was actually asked.</summary>
    public List<string> Prompts { get; } = [];

    /// <summary>Every request the step runner sent, so a test can check the agent and model too.</summary>
    public List<AgentRunRequest> Requests { get; } = [];

    public async IAsyncEnumerable<AgentEvent> RunAsync(
        AgentRunRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Prompts.Add(request.Prompt);
        Requests.Add(request);

        foreach (var next in await script(request))
        {
            yield return next;
        }
    }

    public Task<string> DescribeAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult("claude-code test");

    /// <summary>The effort this agent reports, null unless a test sets one.</summary>
    public string? Effort { get; init; }

    /// <summary>An agent that says something and stops, having touched nothing.</summary>
    public static ScriptedAgent Saying(
        string text,
        AgentOutcome outcome = AgentOutcome.Succeeded,
        string? sessionId = "session") =>
        new(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
            [new AgentRunFinished(outcome, text, TimeSpan.FromSeconds(2), 3, 0.1m, sessionId)]));

    /// <summary>An agent that never starts, the way a missing or broken CLI would not.</summary>
    public static ScriptedAgent ThatCannotStart(string reason) =>
        new(_ => throw new KnowledgeNetworkCode.Orchestration.Processes.ProcessRunException(reason));

    /// <summary>
    /// An agent that presses <paramref name="press"/> through <paramref name="buttons"/> before it
    /// finishes, the way a reviewer presses <c>submit_verdict</c>. A null press presses nothing.
    /// </summary>
    public static ScriptedAgent Reviewing(
        ButtonServer buttons,
        string? press,
        string reply,
        AgentOutcome outcome = AgentOutcome.Succeeded) =>
        new(request =>
        {
            if (press is not null)
            {
                Press(buttons, request, press);
            }

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(outcome, reply, TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        });

    /// <summary>A reviewer that also writes a file, the way one that ignored "do not edit" would.</summary>
    public static ScriptedAgent ReviewingAndEditing(
        ButtonServer buttons,
        string relativePath,
        string contents,
        string press,
        string reply) =>
        new(async request =>
        {
            var full = Path.Combine(request.WorkingDirectory, relativePath);

            Directory.CreateDirectory(Path.GetDirectoryName(full)!);

            await File.WriteAllTextAsync(full, contents);
            Press(buttons, request, press);

            return [new AgentRunFinished(AgentOutcome.Succeeded, reply, TimeSpan.FromSeconds(4), 6, 0.2m, "session")];
        });

    /// <summary>
    /// Sends a <c>tools/call</c> for the verdict button to the step's own address, as the real agent
    /// would over its MCP connection.
    /// </summary>
    internal static void Press(ButtonServer buttons, AgentRunRequest request, string verdict) =>
        Press(buttons, request, VerdictButton.Name, new { verdict });

    /// <summary>Sends a <c>tools/call</c> for one named button, as the real agent would.</summary>
    internal static void Press(ButtonServer buttons, AgentRunRequest request, string name, object arguments)
    {
        if (request.ButtonsAddress is not { Length: > 0 } address)
        {
            return;
        }

        var token = address.Split('/')[^2];

        var body = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "tools/call",
            @params = new { name, arguments },
        });

        buttons.Answer(token, body);
    }

    /// <summary>
    /// A conflict judge that presses its reports and then done, the way a real one would.
    /// </summary>
    public static ScriptedAgent Judging(
        ButtonServer buttons,
        IReadOnlyList<(string Criterion, string Seen, string Evidence, string? ProposedName)> reports,
        bool done = true,
        AgentOutcome outcome = AgentOutcome.Succeeded,
        IReadOnlyList<(string Criterion, string Seen, string Evidence, string Question)>? asks = null,
        string? summary = null) =>
        new(request =>
        {
            foreach (var report in reports)
            {
                Press(
                    buttons,
                    request,
                    JudgeButtons.ReportSituation,
                    new
                    {
                        criterion = report.Criterion,
                        seen = report.Seen,
                        evidence = report.Evidence,
                        proposedName = report.ProposedName,
                    });
            }

            foreach (var ask in asks ?? [])
            {
                Press(
                    buttons,
                    request,
                    JudgeButtons.AskPerson,
                    new
                    {
                        criterion = ask.Criterion,
                        seen = ask.Seen,
                        evidence = ask.Evidence,
                        question = ask.Question,
                    });
            }

            if (summary is not null)
            {
                Press(
                    buttons,
                    request,
                    JudgeButtons.SummarizeReviews,
                    new { paragraph = summary });
            }

            if (done)
            {
                Press(buttons, request, JudgeButtons.Done, new { });
            }

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(outcome, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        });

    /// <summary>
    /// A check that reports each of <paramref name="failures"/> and then presses its answer, the
    /// way a real check does before it finishes.
    /// </summary>
    public static ScriptedAgent Checking(
        ButtonServer buttons,
        string verdict,
        string reply = "",
        string? because = null,
        IReadOnlyList<string>? failures = null,
        AgentOutcome outcome = AgentOutcome.Succeeded)
    {
        var presses = new List<(string Name, object Arguments)>();

        foreach (var failure in failures ?? [])
        {
            presses.Add((ReportFindingButton.Name, new
            {
                bucket = "MUST_FIX",
                what = failure,
                failure,
            }));
        }

        presses.Add((CheckButton.Name, new { verdict, because }));

        return Pressing(buttons, presses, reply, outcome);
    }

    /// <summary>
    /// An agent that presses each of <paramref name="presses"/> through <paramref name="buttons"/>
    /// before it finishes, and then says <paramref name="reply"/>.
    /// </summary>
    public static ScriptedAgent Pressing(
        ButtonServer buttons,
        IReadOnlyList<(string Name, object Arguments)> presses,
        string reply,
        AgentOutcome outcome = AgentOutcome.Succeeded) =>
        new(request =>
        {
            foreach (var (name, arguments) in presses)
            {
                Press(buttons, request, name, arguments);
            }

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(outcome, reply, TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        });

    /// <summary>
    /// An agent that presses <paramref name="firstPresses"/> on its first run and
    /// <paramref name="secondPresses"/> on the run after it, the way a Check or Review that forgot
    /// its answer and was asked once more does. The second run reports a session id of its own, and
    /// numbers that differ from the first's, so a test can tell the two apart.
    /// </summary>
    public static ScriptedAgent AskedAgain(
        ButtonServer buttons,
        IReadOnlyList<(string Name, object Arguments)> secondPresses,
        IReadOnlyList<(string Name, object Arguments)>? firstPresses = null,
        string firstReply = "First words.",
        string secondReply = "Second words.",
        AgentOutcome secondOutcome = AgentOutcome.Succeeded,
        string? sessionId = "session")
    {
        var calls = 0;

        return new(request =>
        {
            var call = ++calls;

            foreach (var (name, arguments) in call == 1 ? firstPresses ?? [] : secondPresses)
            {
                Press(buttons, request, name, arguments);
            }

            return Task.FromResult<IReadOnlyList<AgentEvent>>(call == 1
                ? [new AgentRunFinished(AgentOutcome.Succeeded, firstReply, TimeSpan.FromSeconds(2), 3, 0.1m, sessionId)]
                : [new AgentRunFinished(secondOutcome, secondReply, TimeSpan.FromSeconds(1), 2, 0.05m, "asked-session")]);
        });
    }

    /// <summary>An agent that edits the working copy, the way a real one would.</summary>
    public static ScriptedAgent Editing(
        string relativePath,
        string contents,
        string text,
        AgentOutcome outcome = AgentOutcome.Succeeded) =>
        new(async request =>
        {
            var full = Path.Combine(request.WorkingDirectory, relativePath);

            Directory.CreateDirectory(Path.GetDirectoryName(full)!);

            await File.WriteAllTextAsync(full, contents);

            return [new AgentRunFinished(outcome, text, TimeSpan.FromSeconds(4), 6, 0.2m, "session")];
        });
}
