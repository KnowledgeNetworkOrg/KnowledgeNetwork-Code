using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Builders;

/// <summary>
/// What each agent step does with what the agent produced.
/// </summary>
/// <remarks>
/// The rules under test are the ones that stop a run reporting success it did not earn: a change
/// that changed nothing is not a change, and a check that never said whether it passed is not a
/// pass.
/// <para>
/// The helpers every test shares, not a test class itself: each subject is its own class derived
/// from this one (<c>AgentStepRunnerRunAsyncEditTests</c> and the rest), because xUnit runs one
/// class's tests one after another and separate classes side by side.
/// </para>
/// </remarks>
public abstract partial class AgentStepRunnerTestsBase
{
    private protected static readonly TaskBrief Brief = new()
    {
        Repository = "someone/some-repo",
        CardNumber = 31,
        Title = "The agent steps",
        Body = "Make plan, edit, check and review real.",
    };

    /// <summary>
    /// The branch most runs here are on. The builder's usual run has none, so a test that needs one
    /// says <c>OnBranch(RunBranch)</c>.
    /// </summary>
    private protected const string RunBranch = "run/31-the-agent-steps-0badcafe";

    /// <summary>
    /// The real one rather than a stand-in, because what ends up inside a step's commit is part of
    /// what these tests are checking, and a pretend one would put nothing there.
    /// </summary>
    private protected static readonly IRunRecordFile Record = new RunRecordFile(NullLogger<RunRecordFile>.Instance);

    private protected static async Task<AgentStepResult> Run(
        TempRepository repository,
        IAgentHarness agent,
        RunStepKind kind)
    {
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits).Build();

        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch(RunBranch).Build();

        // The usual run holds each kind once, so the kind is enough to find the position.
        var position = run.Steps.ToList().FindIndex(step => step.Kind == kind);

        return await runner.RunAsync(run, position, Brief);
    }

    /// <summary>The three answers a reviewer may press, and one in a different case.</summary>
    private protected static readonly (string Press, string Recorded, ReviewVerdict Verdict)[] ReviewVerdicts =
    [
        ("PASS", "PASS", ReviewVerdict.Pass),
        ("MINOR", "MINOR", ReviewVerdict.Minor),
        ("REVISE", "REVISE", ReviewVerdict.Revise),
        ("revise", "REVISE", ReviewVerdict.Revise),
    ];

    /// <summary>
    /// The run with a person's answer sealed at a gate, marked the way the coordinator marks an
    /// answered gate before it carries on.
    /// </summary>
    private protected static async Task<Run> AnsweredAsync(
        TempRepository repository,
        Run run,
        int position,
        string words,
        DecideAnswer? choice = DecideAnswer.ContinueWithFeedback)
    {
        var answered = await new PersonStepRunner(
                repository.Commits,
                Record,
                NullLogger<PersonStepRunner>.Instance,
                new StepSeal(repository.Commits, Record, NullLogger<StepSeal>.Instance))
            .AnswerAsync(run, position, words);

        answered.Succeeded.ShouldBeTrue();

        return run
            .Succeeded(position, answered.Detail)
            .Recording(position, answered.Commit, sessionId: null)
            .WithStep(position, step => step with { Decision = LoopRules.IsDecision(step) ? choice : null });
    }

    /// <summary>The run with one more agent step run and recorded; the step must succeed.</summary>
    private protected static async Task<Run> RanAsync(
        TempRepository repository,
        Run run,
        int position,
        IAgentHarness agent)
    {
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, position, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);

        return After(run, (position, result));
    }

    /// <summary>
    /// A run walked through a plan, a change and a review, so the Edit at position 4 has both the
    /// plan and the review to be handed.
    /// </summary>
    private protected static async Task<Run> BeforeTheFixAsync(TempRepository repository, Run run)
    {
        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        planned.Succeeded.ShouldBeTrue();

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 2, Brief);

        edited.Succeeded.ShouldBeTrue();

        var reviewer = ScriptedAgent.Reviewing(
            AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited)), 3, Brief);

        reviewed.Succeeded.ShouldBeTrue();

        return After(run, (1, planned), (2, edited), (3, reviewed));
    }

    /// <summary>
    /// A run whose Review is followed by a Check and only then by an Edit, walked through a plan, a
    /// change, a clean review and a check that gave the reply scripted, so the Edit at position 5
    /// has that check's words to be handed.
    /// </summary>
    /// <remarks>
    /// The check is marked succeeded whatever it said. The coordinator records a Check that goes
    /// round the Check loop as fix requested, but the step after it is handed the same words either way:
    /// the lookup reads commits, not states.
    /// </remarks>
    private protected static async Task<Run> BeforeTheCheckFixAsync(
        TempRepository repository,
        Run run,
        string checkReply,
        string failure = "ReaderTests fails.")
    {
        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 2, Brief);

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        var reviewed = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited)), 3, Brief);

        var checker = ScriptedAgent.Checking(
            AgentStepRunnerBuilder.Buttons, "FAIL", checkReply, failures: [failure]);
        var checkedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(checker), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited), (3, reviewed)), 4, Brief);

        checkedResult.Commit.ShouldNotBeNull();

        return After(run, (1, planned), (2, edited), (3, reviewed), (4, checkedResult));
    }

    /// <summary>
    /// The run with each result marked at its position and its commit recorded, the way the
    /// coordinator hands a run to the next step.
    /// </summary>
    /// <remarks>
    /// What the step ran with travels too. A step's file name carries the model it ran with, so a
    /// run handed on without that fact makes the next step compute a different name and find
    /// nothing — the tests would pass only while no step names a model.
    /// </remarks>
    private protected static Run After(Run run, params (int Position, AgentStepResult Result)[] ran)
    {
        foreach (var (position, result) in ran)
        {
            run = run
                .Succeeded(position, result.Detail)
                .Recording(
                    position,
                    result.Commit,
                    result.SessionId,
                    result.RanWith,
                    result.CheckVerdict,
                    verdict: result.Verdict,
                    findings: result.Findings);
        }

        return run;
    }

    private protected static FindingReport Report(string id, FindingBucket bucket = FindingBucket.MustFix) => new()
    {
        Id = id,
        Bucket = bucket,
        What = "the reader does not buffer",
        File = "src/Reader.cs",
        Line = 2,
        Breaks = "the card asks for buffering",
    };

    private protected static StepFindings Reported(params FindingReport[] reports) => new() { Reports = reports };

    /// <summary>The tool names the step's own address offers, read the way a real agent would.</summary>
    private protected static IReadOnlyList<string> ToolsOf(AgentRunRequest request)
    {
        if (request.ButtonsAddress is not { Length: > 0 } address)
        {
            return [];
        }

        var token = address.Split('/')[^2];
        var reply = AgentStepRunnerBuilder.Buttons.Answer(
            token, """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");

        return System.Text.Json.Nodes.JsonNode.Parse(reply.Body!)!["result"]!["tools"]!.AsArray()
            .Select(tool => tool!["name"]!.GetValue<string>())
            .ToList();
    }
}
