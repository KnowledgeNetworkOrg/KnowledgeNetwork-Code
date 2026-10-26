using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncSecondReviewerTests : AgentStepRunnerTestsBase
{
    private static StepBuilder InTheReviews(StepBuilder step) =>
        step.InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews);

    private static string OnDisk(TempRepository repository, string relative) =>
        GitPaths.OnDisk(repository.Path, relative);

    private static ScriptedAgent Finishing(string reply, Func<AgentRunRequest, Task>? whileRunning = null) =>
        new(async request =>
        {
            if (whileRunning is not null)
            {
                await whileRunning(request);
            }

            return [new AgentRunFinished(AgentOutcome.Succeeded, reply, TimeSpan.FromSeconds(2), 3, 0.1m, "session")];
        });

    /// <summary>
    /// A run walked through a plan, a change and a clean review, which ends with a commit and a words
    /// file, so the second reviewer is next at position 4 and its partner is at 3.
    /// </summary>
    private static async Task<Run> ThroughACleanReviewAsync(TempRepository repository)
    {
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                InTheReviews(StepBuilder.Review()),
                InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Changed the reader."));

        return await RanAsync(
            repository, run, 3, ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none."));
    }

    private static async Task AssertPartnerWordsFileUntouchedAsync(TempRepository repository, Run run, string wordsBefore)
    {
        var partner = run.Steps[3];
        var partnerFile = StepFiles.PathOf(run, partner.Id, partner);

        // Back in the working copy, as it was.
        File.Exists(OnDisk(repository, partnerFile)).ShouldBeTrue("the partner's words file was not put back");
        (await File.ReadAllTextAsync(OnDisk(repository, partnerFile))).ShouldBe(wordsBefore);

        // In the branch, unchanged since the partner's own commit.
        var head = await repository.Commits.HeadAsync(repository.Path);

        (await repository.Commits.FileAsync(repository.Path, head, partnerFile))
            .ShouldBe(await repository.Commits.FileAsync(repository.Path, partner.Commit!, partnerFile));

        // No commit removes it, and no commit apart was made for it.
        var removed = await repository.Git.RunAsync(
            repository.Path, ["log", "--diff-filter=D", "--format=%H", "--", partnerFile]);

        removed.StandardOutput.Trim().ShouldBeEmpty();

        var subjects = await repository.Git.RunAsync(repository.Path, ["log", "--format=%s"]);

        subjects.StandardOutput.ShouldNotContain("Files left by", Case.Sensitive);
    }

    private enum Ending
    {
        Pass,
        Fail,
        Throw,
    }

    // A real working copy: the partner's file really moves aside, and comes back after each ending.
    [NeedsGitFact]
    public async Task RunAsync_SecondReviewer_RunsWithoutItsPartnersWordsFileAndPutsItBack()
    {
        foreach (var ending in Enum.GetValues<Ending>())
        {
            using var repository = await TempRepository.NewAsync();

            var run = await ThroughACleanReviewAsync(repository);
            var partnerFile = StepFiles.PathOf(run, run.Steps[3].Id, run.Steps[3]);
            var before = await File.ReadAllTextAsync(OnDisk(repository, partnerFile));
            var sawPartnerFile = true;

            var reviewer = new ScriptedAgent(request =>
            {
                sawPartnerFile = File.Exists(OnDisk(repository, partnerFile));

                return ending switch
                {
                    Ending.Pass => Passed(request),
                    Ending.Fail => Task.FromResult<IReadOnlyList<AgentEvent>>(
                        [new AgentRunFinished(AgentOutcome.Failed, "It fell over.", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]),
                    _ => throw new InvalidOperationException("The agent blew up."),
                };
            });

            var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits).Build();

            if (ending == Ending.Throw)
            {
                await Should.ThrowAsync<InvalidOperationException>(() => runner.RunAsync(run, 4, Brief));
            }
            else
            {
                var result = await runner.RunAsync(run, 4, Brief);

                result.Succeeded.ShouldBe(ending == Ending.Pass, result.Detail);
                sawPartnerFile.ShouldBeFalse("the reviewer could read its partner's words file");
                await AssertPartnerWordsFileUntouchedAsync(repository, run, before);
            }

            File.Exists(OnDisk(repository, partnerFile)).ShouldBeTrue("the partner's words file was not put back");
            (await File.ReadAllTextAsync(OnDisk(repository, partnerFile))).ShouldBe(before);

            if (ending == Ending.Throw)
            {
                (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeFalse();
            }
        }
    }

    private static Task<IReadOnlyList<AgentEvent>> Passed(AgentRunRequest request)
    {
        ScriptedAgent.Press(AgentStepRunnerBuilder.Buttons, request, VerdictButton.Name, new { verdict = "PASS" });

        return Task.FromResult<IReadOnlyList<AgentEvent>>(
            [new AgentRunFinished(AgentOutcome.Succeeded, "Must fix: none.", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
    }

    // The reviewer's real commit: it holds both steps' endings, though the partner had none when it ran.
    [NeedsGitFact]
    public async Task RunAsync_SecondReviewer_SeesItsPartnerRunningWithNoEndingAndTheCommitShowsBoth()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughACleanReviewAsync(repository);
        var partner = run.Steps[3];

        partner.Detail.ShouldNotBeNullOrEmpty();
        partner.Commit.ShouldNotBeNullOrEmpty();

        var reviewer = Finishing("Must fix: none.", request =>
        {
            ScriptedAgent.Press(AgentStepRunnerBuilder.Buttons, request, VerdictButton.Name, new { verdict = "PASS" });

            return Task.CompletedTask;
        });

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 4, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);

        // The reviewer's own commit holds both endings, as it does for every step.
        var page = await repository.Commits.FileAsync(
            repository.Path, result.Commit!, RunRecordFile.RelativePathOf(run));

        page.ShouldContain("### 4. review — agent — succeeded", Case.Sensitive);
        page.ShouldContain("### 5. review — agent — succeeded", Case.Sensitive);
        page.ShouldContain(partner.Detail!, Case.Sensitive);
        page.ShouldContain(partner.Commit![..7], Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RecordCancelAsync_SecondReviewerStoppedWithItsPartnersWordsMoved_CommitsNoRemovalOfThem()
    {
        // A stop that killed the tool before the step could put the file back leaves it missing,
        // and the cancel commit stages everything.
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughACleanReviewAsync(repository);
        var partnerFile = StepFiles.PathOf(run, run.Steps[3].Id, run.Steps[3]);
        var before = await File.ReadAllTextAsync(OnDisk(repository, partnerFile));

        File.Delete(OnDisk(repository, partnerFile));

        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(ScriptedAgent.Saying("")), repository.Commits).Build();

        var commit = await runner.RecordCancelAsync(run, 4);

        commit.ShouldNotBeNull();

        var changed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-status", "--format=", commit]);

        changed.StandardOutput.ShouldNotContain(partnerFile, Case.Sensitive);
        File.Exists(OnDisk(repository, partnerFile)).ShouldBeTrue();
        (await File.ReadAllTextAsync(OnDisk(repository, partnerFile))).ShouldBe(before);
    }
}
