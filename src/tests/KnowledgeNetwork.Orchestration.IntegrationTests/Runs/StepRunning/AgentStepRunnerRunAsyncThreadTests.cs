using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncThreadTests : AgentStepRunnerTestsBase
{
    [NeedsGitFact]
    public async Task RunAsync_SecondReview_SendsTheEarlierReviewsFile()
    {
        // A repeat review is handed the earlier review so it can restate what is still open
        // instead of raising everything again or silently dropping something.
        // The fit it proves: an agent step's sealed words file is read back out of its commit into a
        // later prompt.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);

        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");
        var edited = await new AgentStepRunnerBuilder(new TestAgentRegistry(editor), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned)), 2, Brief);

        var firstReviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "REVISE", "Must fix:\n1. src/Reader.cs:2 does not buffer.");
        var first = await new AgentStepRunnerBuilder(new TestAgentRegistry(firstReviewer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited)), 3, Brief);

        first.Succeeded.ShouldBeTrue();

        var fixer = ScriptedAgent.Editing("src/Reader.cs", "one\ntwo\n", "fixed 1");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited), (3, first)), 4, Brief);

        fixedResult.Succeeded.ShouldBeTrue();

        var secondReviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");
        var second = await new AgentStepRunnerBuilder(new TestAgentRegistry(secondReviewer), repository.Commits)
            .Build()
            .RunAsync(After(run, (1, planned), (2, edited), (3, first), (4, fixedResult)), 5, Brief);

        second.Succeeded.ShouldBeTrue();

        var prompt = secondReviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("<review-thread>", Case.Sensitive);
        prompt.ShouldContain("src/Reader.cs:2 does not buffer.", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_AfterADecision_HandsThePersonsAnswerToTheFix()
    {
        // The fit it proves: a person's answer file, written by the real answer path, is read back
        // into a later prompt.
        using var repository = await TempRepository.NewAsync();
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build()
            .WithStep(4, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 0 })
            .WithStep(5, step => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 });

        var reviewed = await BeforeTheFixAsync(repository, run);
        var answer = "Keep going; the empty-file test can wait.";
        var decided = await AnsweredAsync(repository, reviewed, 4, answer);

        var fixer = ScriptedAgent.Saying("1. fixed\nAssumptions: none");
        var fixedResult = await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(decided, 5, Brief);

        fixedResult.Succeeded.ShouldBeTrue();
        fixer.Prompts.ShouldHaveSingleItem().ShouldContain(answer, Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_AnswerCannotBeRead_WarnsInTheRunnersLogAndRunsOnThePlanAlone()
    {
        // Reading never blocks a step. The fit it proves: the runner passes its own logger factory to
        // the prompt builder, so the warning reaches the real log instead of vanishing.
        using var repository = await TempRepository.NewAsync();
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Check(),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .Build();

        var planner = ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none");
        var planned = await new AgentStepRunnerBuilder(new TestAgentRegistry(planner), repository.Commits)
            .Build()
            .RunAsync(run, 1, Brief);
        var approved = await AnsweredAsync(repository, After(run, (1, planned)), 2, "Keep the old reader.");

        var factory = new RecordingLoggerFactory();
        var editor = ScriptedAgent.Editing("src/Reader.cs", "one\n", "Done.");

        var edited = await new AgentStepRunnerBuilder(
                new TestAgentRegistry(editor),
                new CommitsThatCannotReadAnswers(repository.Commits))
            .WithLoggerFactory(factory)
            .Build()
            .RunAsync(approved, 3, Brief);

        edited.Succeeded.ShouldBeTrue();

        factory.EntriesOf<StepInstructions>().ShouldContain(entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("could not read the answer"));
    }

    /// <summary>Real commits, except that a person's answer file cannot be read, so the log warning can be reached.</summary>
    private sealed class CommitsThatCannotReadAnswers(IStepCommits real) : DelegatingStepCommits(real)
    {
        public override Task<string> FileAsync(
            string directory, string commit, string path, CancellationToken cancellationToken = default) =>
            path.EndsWith("-person.md", StringComparison.Ordinal)
                ? throw new GitCommandException("git could not be started", GitFailure.CouldNotRunGit)
                : Inner.FileAsync(directory, commit, path, cancellationToken);
    }
}
