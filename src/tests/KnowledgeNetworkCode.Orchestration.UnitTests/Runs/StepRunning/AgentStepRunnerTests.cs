using System.Reflection;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>
/// The shape of the agent step runner itself, and the prompts it sends when earlier steps' words
/// are seeded rather than run.
/// </summary>
public sealed partial class AgentStepRunnerTests
{
    private const string RunBranch = "run/31-the-agent-steps-0badcafe";

    private static readonly TaskBrief Brief = new()
    {
        Repository = "someone/some-repo",
        CardNumber = 31,
        Title = "The agent steps",
        Body = "Make plan, edit, check and review real.",
    };

    [Fact]
    public void Constructor_Always_TakesNoOptionalParts()
    {
        // A part left out changes what a run does without a word, so the tool always provides every
        // part and the test builder is the only place allowed to leave one out.
        var optional = typeof(AgentStepRunner)
            .GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .SelectMany(constructor => constructor.GetParameters())
            .Where(parameter => parameter.HasDefaultValue)
            .Select(parameter => parameter.Name);

        optional.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_EditAfterApprove_SendsThePersonsAnswerBesideThePlan()
    {
        using var folder = new TempFolder("kn-run-");
        var commits = new InMemoryStepCommits();
        commits.Start(folder.Path);

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(folder.Path)
            .OnBranch(RunBranch)
            .Build();

        var plan = "1. Buffer the reads.\nAssumptions: none";
        var answer = "Do not buffer. The files are tiny; keep the old reader.";

        var planned = await commits.SealWordsAsync(run, 1, plan);
        run = run.Succeeded(1, "Wrote a plan.").Recording(1, planned, "session");

        var approved = await commits.SealWordsAsync(run, 2, answer);
        run = run.Succeeded(2, "The person answered.").Recording(2, approved, sessionId: null);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), commits)
            .Build()
            .RunAsync(run, 3, Brief);

        var prompt = editor.Prompts.ShouldHaveSingleItem();

        edited.Succeeded.ShouldBeTrue();
        prompt.ShouldBe(AgentPrompts.Edit(Brief, plan, answer));
        prompt.ShouldContain("1. Buffer the reads.", Case.Sensitive);
        prompt.ShouldContain(answer, Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_FirstRoundFix_SendsNoThread()
    {
        using var folder = new TempFolder("kn-run-");
        var commits = new InMemoryStepCommits();
        commits.Start(folder.Path);

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit().InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(folder.Path)
            .OnBranch(RunBranch)
            .Build();

        var plan = "1. Buffer the reads.\nAssumptions: none";
        var review = "Must fix:\n1. src/Reader.cs:2 does not buffer.";

        var planned = await commits.SealWordsAsync(run, 1, plan);
        run = run.Succeeded(1, "Wrote a plan.").Recording(1, planned, "session");

        var edited = await commits.SealWordsAsync(run, 2, "Done.");
        run = run.Succeeded(2, "Made the change.").Recording(2, edited, "session");

        var reviewed = await commits.SealWordsAsync(run, 3, review);
        run = run
            .Succeeded(3, "Reviewed the change: REVISE.")
            .Recording(3, reviewed, "session", verdict: ReviewVerdict.Revise);

        var fixer = ScriptedAgent.Saying("1. fixed\nAssumptions: none");
        await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), commits)
            .Build()
            .RunAsync(run, 4, Brief);

        fixer.Prompts.ShouldHaveSingleItem().ShouldBe(AgentPrompts.Fix(Brief, plan, review));
    }
}
