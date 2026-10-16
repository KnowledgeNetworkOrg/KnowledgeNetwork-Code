using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>
/// What each agent step does with what the agent produced.
/// </summary>
/// <remarks>
/// The rules under test are the ones that stop a run reporting success it did not earn: a change
/// that changed nothing is not a change, and a check that never said whether it passed is not a
/// pass.
/// </remarks>
public sealed partial class AgentStepRunnerTests
{
    private static readonly TaskBrief Brief = new()
    {
        Repository = "someone/some-repo",
        CardNumber = 31,
        Title = "The agent steps",
        Body = "Make plan, edit, check and review real.",
    };

    /// <summary>
    /// The real one rather than a stand-in, because what ends up inside a step's commit is part of
    /// what these tests are checking, and a pretend one would put nothing there.
    /// </summary>
    private static readonly IRunRecordFile Record = new RunRecordFile(NullLogger<RunRecordFile>.Instance);

    private static async Task<AgentStepResult> Run(
        TempRepository repository,
        IAgentHarness agent,
        RunStepKind kind)
    {
        var runner = new AgentStepRunner(new TestAgentRegistry(agent), repository.Commits, Record, new RunEventHub(), NullLogger<AgentStepRunner>.Instance);

        // The default list holds each kind once, so the kind is enough to find the position.
        var position = Workflow.Default.Steps.ToList().FindIndex(step => step.Kind == kind);

        return await runner.RunAsync(NewRun(repository.Path), position, Brief);
    }

    /// <summary>A step runner over a test repository's own git, or over commits that misbehave.</summary>
    private static AgentStepRunner Runner(
        TempRepository repository,
        IAgentHarness agent,
        IStepCommits? commits = null) =>
        new(
            new TestAgentRegistry(agent),
            commits ?? repository.Commits,
            Record,
            new RunEventHub(),
            NullLogger<AgentStepRunner>.Instance);

    /// <summary>
    /// A run carrying a review at position 3, as the default list does, with the commit the run
    /// started from known, so the reviewer can be handed the change.
    /// </summary>
    private static Run RunWithAReview(string? directory, string? baseCommit = null) =>
        NewRun(directory) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

    /// <summary>The three answers a reviewer may give, and one in a different case.</summary>
    private static readonly (string Reply, string Recorded, ReviewVerdict Verdict)[] ReviewVerdicts =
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
    private static async Task<Run> AnsweredAsync(
        TempRepository repository,
        Run run,
        int position,
        string words,
        DecideAnswer? choice = DecideAnswer.ContinueWithFeedback)
    {
        var answered = await new PersonStepRunner(repository.Commits, Record, NullLogger<PersonStepRunner>.Instance)
            .AnswerAsync(run, position, words);

        Assert.True(answered.Succeeded);

        return run
            .Succeeded(position, answered.Detail)
            .Recording(position, answered.Commit, sessionId: null)
            .WithStep(position, step => step with { Decision = LoopRules.IsDecision(step) ? choice : null });
    }

    /// <summary>
    /// A run whose list puts an Edit directly after a Review, at position 4.
    /// </summary>
    private static Run RunWithAFix(string? directory, string? baseCommit = null) =>
        NewRun(directory) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

    /// <summary>A run whose Review is followed by a Check and only then by an Edit, at position 5.</summary>
    private static Run RunWithAReviewCheckThenEdit(string? directory, string? baseCommit = null) =>
        NewRun(directory) with
        {
            BaseCommit = baseCommit,
            Steps = Workflow.NewSteps(Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Edit,
                RunStepKind.Review,
                RunStepKind.Check,
                RunStepKind.Edit,
                RunStepKind.Land)),
        };

    /// <summary>The run with one more agent step run and recorded; the step must succeed.</summary>
    private static async Task<Run> RanAsync(
        TempRepository repository,
        Run run,
        int position,
        IAgentHarness agent)
    {
        var result = await Runner(repository, agent).RunAsync(run, position, Brief);

        Assert.True(result.Succeeded, result.Detail);

        return After(run, (position, result));
    }

    /// <summary>
    /// A run walked through a plan, a change and a review, so the Edit at position 4 has both the
    /// plan and the review to be handed.
    /// </summary>
    private static async Task<Run> BeforeTheFixAsync(TempRepository repository, Run run)
    {
        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        Assert.True(planned.Succeeded);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        Assert.True(edited.Succeeded);

        var reviewer = ScriptedAgent.Saying("REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");
        var reviewed = await Runner(repository, reviewer).RunAsync(
            After(run, (1, planned), (2, edited)), 3, Brief);

        Assert.True(reviewed.Succeeded);

        return After(run, (1, planned), (2, edited), (3, reviewed));
    }

    /// <summary>
    /// A run from <see cref="RunWithAReviewCheckThenEdit"/> walked through a plan, a change, a
    /// clean review and a check that gave the reply scripted, so the Edit at position 5 has that
    /// check's words to be handed.
    /// </summary>
    /// <remarks>
    /// The check is marked succeeded whatever it said. The coordinator records a Check that goes
    /// round the Check loop as fix requested, but the step after it is handed the same words either way:
    /// the lookup reads commits, not states.
    /// </remarks>
    private static async Task<Run> BeforeTheCheckFixAsync(TempRepository repository, Run run, string checkReply)
    {
        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await Runner(repository, planner).RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await Runner(repository, editor).RunAsync(After(run, (1, planned)), 2, Brief);

        var reviewer = ScriptedAgent.Saying("PASS\n\nMust fix: none.");
        var reviewed = await Runner(repository, reviewer).RunAsync(After(run, (1, planned), (2, edited)), 3, Brief);

        var checker = ScriptedAgent.Saying(checkReply);
        var checkedResult = await Runner(repository, checker).RunAsync(
            After(run, (1, planned), (2, edited), (3, reviewed)), 4, Brief);

        Assert.NotNull(checkedResult.Commit);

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
    private static Run After(Run run, params (int Position, AgentStepResult Result)[] ran)
    {
        foreach (var (position, result) in ran)
        {
            run = run
                .Succeeded(position, result.Detail)
                .Recording(position, result.Commit, result.SessionId, result.RanWith);
        }

        return run;
    }

    /// <summary>A list of steps each named for its kind.</summary>
    internal static IReadOnlyList<WorkflowStep> Kinds(params RunStepKind[] kinds) =>
        kinds
            .Select(kind => new WorkflowStep
            {
                Kind = kind,
                Name = kind.ToString(),
                Performer = Workflow.PerformerOf(kind),
            })
            .ToList();

    private static Run NewRun(string? directory) => new()
    {
        Id = "a3f21b9c",
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
        NextStepId = Workflow.Default.Steps.Count + 1,
        Directory = directory,
        Branch = "run/31-the-agent-steps-0badcafe",
    };
}
