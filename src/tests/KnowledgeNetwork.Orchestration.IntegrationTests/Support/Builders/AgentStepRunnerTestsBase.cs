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
        ITestRepository repository,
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
    /// Seeds a step that an earlier step's words stand in for: its words file is written, committed
    /// with that file alone and recorded against the run, so the next step reads the words as it
    /// would read a run step's. The commit carries no record page, unlike a real step's.
    /// </summary>
    /// <remarks>
    /// A step seeded with a <paramref name="ranWith"/> is named for its model the way a real one is,
    /// so a later step computes the same file name. The findings section is written before
    /// <c>Recording</c> numbers the reports, so a report seeded without an id shows a null id in the
    /// file while the run holds the assigned one; no test reads that section back from a seeded file.
    /// </remarks>
    private protected static async Task<Run> SeededAsync(
        ITestRepository repository,
        Run run,
        int position,
        string words,
        ReviewVerdict? verdict = null,
        CheckVerdict? checkVerdict = null,
        StepFindings? findings = null,
        StepRanWith? ranWith = null)
    {
        if (ranWith is not null)
        {
            run = run.Recording(position, commit: null, sessionId: null, ranWith: ranWith);
        }

        var step = run.Steps[position];
        var path = StepFiles.PathOf(run, step.Id, step);

        await StepFiles.WriteAsync(
            repository.Path, path, StepFiles.WithFindings(words, findings), CancellationToken.None);

        var commit = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = $"{step.Name} #31",
            AlsoStage = [path],
        });

        return run
            .Succeeded(position, words)
            .Recording(
                position,
                commit,
                sessionId: null,
                ranWith: ranWith,
                checkVerdict: checkVerdict,
                verdict: verdict,
                findings: findings);
    }

    /// <summary>
    /// A run whose plan, change and review are seeded, so the Edit at position 4 has both the plan
    /// and the review to be handed.
    /// </summary>
    /// <param name="reviewRaisesFindings">
    /// Whether the seeded review pressed a Must fix finding for the Edit to answer. False seeds a
    /// review that pressed nothing, for the Edit that finds nothing to fix.
    /// </param>
    private protected static async Task<Run> BeforeTheFixSeededAsync(
        ITestRepository repository, Run run, bool reviewRaisesFindings = true)
    {
        run = await SeededAsync(repository, run, 1, "1. Buffer the reads.\nAssumptions: none");
        run = await SeededAsync(repository, run, 2, "Done.");

        return await SeededAsync(
            repository,
            run,
            3,
            reviewRaisesFindings ? "Must fix:\n1. src/Reader.cs:2 does not buffer." : "Must fix: none.",
            verdict: ReviewVerdict.Revise,
            findings: reviewRaisesFindings ? new StepFindings { Reports = [Report("R0-1")] } : null);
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
    /// A run whose Review is followed by a Check and only then by an Edit, with the earlier plan,
    /// change and clean review seeded, so the Edit at position 5 has that check's words to be handed.
    /// </summary>
    /// <remarks>
    /// The check carries the failed verdict and the finding the Fix must answer. Its step state is
    /// left succeeded: later steps read commits for the words and the ledger for the findings, not
    /// the state a coordinator would have moved.
    /// </remarks>
    private protected static async Task<Run> BeforeTheCheckFixAsync(
        ITestRepository repository,
        Run run,
        string checkReply,
        string failure = "ReaderTests fails.")
    {
        run = await SeededAsync(repository, run, 1, "1. Buffer the reads.\nAssumptions: none");
        run = await SeededAsync(repository, run, 2, "Done.");
        run = await SeededAsync(repository, run, 3, "Must fix: none.", verdict: ReviewVerdict.Pass);

        return await SeededAsync(
            repository,
            run,
            4,
            checkReply,
            checkVerdict: CheckVerdict.Fail,
            findings: new StepFindings
            {
                Reports = [new FindingReport { Bucket = FindingBucket.MustFix, What = failure, Failure = failure }],
            });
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
