using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.StepRunning;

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
    /// A run whose plan, change and clean review are seeded, which ends with a commit and a words
    /// file, so the second reviewer is next at position 4 and its partner is at 3.
    /// </summary>
    private static async Task<Run> ThroughACleanReviewAsync(ITestRepository repository)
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

        run = await SeededAsync(repository, run, 1, "1. Buffer the reads.\nAssumptions: none");
        run = await SeededAsync(repository, run, 2, "Changed the reader.");

        return await SeededAsync(repository, run, 3, "Must fix: none.", verdict: ReviewVerdict.Pass);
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

    // The reviewer's commit holds both steps' endings, though the partner's own commit carries no
    // record page.
    [Fact]
    public async Task RunAsync_SecondReviewer_SeesItsPartnerEndedAndTheCommitShowsBoth()
    {
        using var repository = new SeededRepository();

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

        // The reviewer's own commit holds both endings, as it does for every step. The store numbers
        // its commits, so every short id reads `0000000` and a check for the partner's would pass
        // without its line; the two headings and the partner's detail show the page carries both.
        var page = await repository.Commits.FileAsync(
            repository.Path, result.Commit!, RunRecordFile.RelativePathOf(run));

        page.ShouldContain("### 4. review — agent — succeeded", Case.Sensitive);
        page.ShouldContain("### 5. review — agent — succeeded", Case.Sensitive);
        page.ShouldContain(partner.Detail!, Case.Sensitive);
    }

    // A paired reviewer reads without writing anything, and only sealing writes its words and commit.
    [NeedsGitFact]
    public async Task RunReviewAsync_BothReviewersRunning_WritesNothingUntilItsDraftIsSealed()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughACleanReviewAsync(repository);

        // Both reviewers run together, so neither has ended for the other to be set apart from.
        var together = run
            .WithStep(3, step => step with { State = RunStepState.Running })
            .WithStep(4, step => step with { State = RunStepState.Running });

        var head = await repository.Commits.HeadAsync(repository.Path);
        var reviewer = new ScriptedAgent(Passed);
        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits).Build();

        var read = await runner.RunReviewAsync(together, 4, Brief);

        read.Draft.ShouldNotBeNull();
        read.EndedBeforeRunning.ShouldBeNull();

        // Nothing of the reviewer's reached the branch, the working copy or the run's record.
        (await repository.Commits.HeadAsync(repository.Path)).ShouldBe(head);
        (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeFalse();

        // The first reviewer has sealed in list order, so the second's page carries its ending.
        var afterFirst = together.WithStep(3, step => step with
        {
            State = RunStepState.Succeeded,
            Detail = "The first reviewer went fine.",
        });

        var sealedResult = await runner.SealReviewAsync(read.Draft!, afterFirst, Brief);

        sealedResult.Succeeded.ShouldBeTrue(sealedResult.Detail);
        sealedResult.Commit.ShouldNotBeNull();
        (await repository.Commits.HeadAsync(repository.Path)).ShouldNotBe(head);

        var words = read.Draft!.WordsFile;

        (await repository.Commits.FileAsync(repository.Path, sealedResult.Commit!, words)).ShouldNotBeNull();

        var page = await repository.Commits.FileAsync(
            repository.Path, sealedResult.Commit!, RunRecordFile.RelativePathOf(together));

        page.ShouldContain("The first reviewer went fine.", Case.Sensitive);
    }

    [Fact]
    public async Task RunReviewAsync_ReviewerRan_DraftCarriesTheStepsCost()
    {
        using var repository = new SeededRepository();

        var run = await ThroughACleanReviewAsync(repository);
        var reviewer = new ScriptedAgent(Passed);

        var read = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunReviewAsync(run, 4, Brief);

        read.Draft.ShouldNotBeNull();

        var cost = read.Draft!.Cost.ShouldNotBeNull();

        cost.StepId.ShouldBe(run.Steps[4].Id);
        cost.Attempt.ShouldBe(run.Steps[4].Attempt);
        cost.Outcome.ShouldBe(AgentOutcome.Succeeded);
        cost.SizeInDollars.ShouldBe(0.1m);
        cost.Turns.ShouldBe(3);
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
