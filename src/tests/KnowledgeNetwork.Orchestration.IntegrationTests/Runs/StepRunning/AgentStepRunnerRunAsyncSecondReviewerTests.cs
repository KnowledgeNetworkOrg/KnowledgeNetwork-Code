using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

public sealed class AgentStepRunnerRunAsyncSecondReviewerTests : AgentStepRunnerTestsBase
{
    private const string JourneyWords = "JOURNEY-WORDS: the reviewer's own account of this round.";

    private const string SecondWords = "SECOND-WORDS: the second reviewer's own account of this round.";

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
    /// A block run walked through a plan, a change, a review that raised R0-1, the Fix that answered
    /// it and the reviewer's review of the next round, so the second reviewer is next at position 6.
    /// </summary>
    /// <remarks>
    /// Position 7 is the Fix after the two reviewers. With <paramref name="raisesAFinding"/> the
    /// reviewer's review also raises R1-2, which its partner must never be handed.
    /// </remarks>
    private static async Task<Run> ThroughTheJourneyReviewerAsync(TempRepository repository, bool raisesAFinding = false)
    {
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                InTheReviews(StepBuilder.Review()),
                InTheReviews(StepBuilder.Edit()).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 1).AsReviewer(ReviewerRole.Second),
                InTheReviews(StepBuilder.Edit()).InsertedBy(RunStepOrigin.ReviewLoop, 2),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Changed the reader."));
        run = await RanAsync(repository, run, 3, ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [
                (ReportFindingButton.Name, new
                {
                    bucket = "MUST_FIX",
                    what = "the reader does not buffer",
                    file = "src/Reader.cs",
                    line = 2,
                    breaks = "the card asks for buffering",
                }),
                (VerdictButton.Name, new { verdict = "REVISE" }),
            ],
            "Must fix:\n1. src/Reader.cs:2 does not buffer."));

        run = await RanAsync(repository, run, 4, Finishing(
            "Fix words: buffered the reads.",
            async request =>
            {
                await File.WriteAllTextAsync(Path.Combine(request.WorkingDirectory, "src", "Reader.cs"), "one\ntwo\n");

                ScriptedAgent.Press(
                    AgentStepRunnerBuilder.Buttons,
                    request,
                    AnswerFindingButton.Name,
                    new { id = "R0-1", answer = "FIXED", because = "buffered the reads in src/Reader.cs:2" });
            }));

        var presses = new List<(string Name, object Arguments)>
        {
            (AnswerFindingButton.Name, new { id = "R0-1", answer = "FIXED" }),
        };

        if (raisesAFinding)
        {
            presses.Add((ReportFindingButton.Name, new
            {
                bucket = "OPTIONAL",
                what = "the reviewer's own new worry",
                file = "src/Reader.cs",
                line = 3,
                breaks = "the card asks for tidy buffers",
            }));
        }

        presses.Add((VerdictButton.Name, new { verdict = raisesAFinding ? "MINOR" : "PASS" }));

        return await RanAsync(
            repository, run, 5, ScriptedAgent.Pressing(AgentStepRunnerBuilder.Buttons, presses, JourneyWords));
    }

    /// <summary>
    /// A block run of a plan, a change and one reviewer's clean review, so the second reviewer is
    /// next at position 4 with no Fix between them.
    /// </summary>
    private static async Task<Run> ThroughACleanReviewWithNoFixAsync(TempRepository repository)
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
            repository, run, 3, ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", JourneyWords));
    }

    /// <summary>
    /// A block run of a plan, a change, <paramref name="fixes"/> test Fixes and the reviewer's review
    /// after them at position 3 + <paramref name="fixes"/>, which has not run.
    /// </summary>
    private static async Task<Run> ThroughTestFixesAsync(
        TempRepository repository, int fixes, string padding = "", IReadOnlyList<string>? paddings = null)
    {
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);

        var steps = new List<StepBuilder>
        {
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
        };

        for (var round = 1; round <= fixes; round++)
        {
            steps.Add(StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests)
                .InsertedBy(RunStepOrigin.ReviewLoop, round));
        }

        steps.Add(InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, fixes));
        steps.Add(StepBuilder.Land());

        var run = RunBuilder.WithSteps(steps.ToArray())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Changed the reader."));

        for (var round = 1; round <= fixes; round++)
        {
            run = await RanAsync(
                repository,
                run,
                2 + round,
                ScriptedAgent.Editing("src/Reader.cs", string.Concat(Enumerable.Repeat("line\n", round + 1)), $"FIX-{round}-WORDS: made the tests pass.{paddings?[round - 1] ?? padding}"));
        }

        return run;
    }

    /// <summary>
    /// A block run of a plan, a change, two test Fixes and the reviewer's clean review after them at
    /// position 5, so the second reviewer is next at position 6 with the Fixes before its partner.
    /// </summary>
    private static async Task<(Run Run, ScriptedAgent Journey)> ThroughTwoFixesAndTheJourneyReviewerAsync(
        TempRepository repository)
    {
        var baseCommit = await repository.Commits.HeadAsync(repository.Path);

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Edit().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests)
                    .InsertedBy(RunStepOrigin.ReviewLoop, 2),
                InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 2),
                InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 2).AsReviewer(ReviewerRole.Second),
                StepBuilder.Land())
            .InDirectory(repository.Path)
            .OnBranch(RunBranch)
            .CutFrom("main", baseCommit)
            .Build();

        run = await RanAsync(repository, run, 1, ScriptedAgent.Saying("1. Buffer the reads.\nAssumptions: none"));
        run = await RanAsync(repository, run, 2, ScriptedAgent.Editing("src/Reader.cs", "one\n", "Changed the reader."));

        for (var round = 1; round <= 2; round++)
        {
            run = await RanAsync(
                repository,
                run,
                2 + round,
                ScriptedAgent.Editing(
                    "src/Reader.cs",
                    string.Concat(Enumerable.Repeat("line\n", round + 1)),
                    $"FIX-{round}-WORDS: made the tests pass."));
        }

        var journey = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", JourneyWords);

        return (await RanAsync(repository, run, 5, journey), journey);
    }

    private static string PreviousStepOf(string prompt)
    {
        var start = prompt.IndexOf("<previous-step>", StringComparison.Ordinal);
        var end = prompt.IndexOf("</previous-step>", StringComparison.Ordinal);

        (start >= 0 && end > start).ShouldBeTrue("the prompt has no previous step");

        return prompt[start..end];
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondReviewer_IsHandedTheSummaryOfTheHistory()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughTheJourneyReviewerAsync(repository, raisesAFinding: true);
        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 6, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        // The card, the plan and the change.
        prompt.ShouldContain(Brief.Body, Case.Sensitive);
        prompt.ShouldContain("1. Buffer the reads.", Case.Sensitive);
        prompt.ShouldContain("src/Reader.cs", Case.Sensitive);
        prompt.ShouldContain("+two", Case.Sensitive);

        // Every finding the ledger knew before the partner's review, with its status, the answer it
        // was given and who raised it: the Fix's claim, and not the partner's FIXED.
        prompt.ShouldContain(
            "<finding id=\"R0-1\" bucket=\"MUST_FIX\" raised-by=\"the reviewer, round 0\" status=\"claimed fixed\">",
            Case.Sensitive);
        prompt.ShouldContain("answer: fixed: buffered the reads in src/Reader.cs:2", Case.Sensitive);

        // Nothing its partner said in this round: not the finding it raised, nor its words.
        prompt.ShouldNotContain("R1-2", Case.Sensitive);
        prompt.ShouldNotContain("the reviewer's own new worry", Case.Sensitive);
        prompt.ShouldNotContain(JourneyWords, Case.Sensitive);

        // No thread of earlier replies, and so no instruction to mark a repeat.
        prompt.ShouldNotContain("<review-thread>", Case.Sensitive);
        prompt.ShouldNotContain("(again)", Case.Sensitive);

        prompt.ShouldContain("Check every answer against the new code, never against the reply", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondReviewerSharingItsPartnersAgentAndModel_IsStillAskedWithTheSecondReviewPrompt()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughACleanReviewWithNoFixAsync(repository);

        // The same agent and model for both reviewers, which a person may choose (ADR-013 §4).
        run = run
            .WithStep(3, step => step with { Agent = "claude", Model = "sonnet" })
            .WithStep(4, step => step with { Agent = "claude", Model = "sonnet" });

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");

        (await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 4, Brief)).Succeeded.ShouldBeTrue();

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("you are the second reviewer, reading this change with fresh eyes", Case.Sensitive);
        prompt.ShouldContain("Check every answer against the new code, never against the reply", Case.Sensitive);
        prompt.ShouldNotContain("If a review thread is above", Case.Sensitive);
        prompt.ShouldNotContain("<review-thread>", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondReviewerInASignOffRound_IsHandedTheLastFixAndNotItsPartnersWords()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughTheJourneyReviewerAsync(repository);
        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");

        (await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 6, Brief)).Succeeded.ShouldBeTrue();

        var previous = PreviousStepOf(reviewer.Prompts.ShouldHaveSingleItem());

        previous.ShouldContain("Fix words: buffered the reads.", Case.Sensitive);
        previous.ShouldNotContain(JourneyWords, Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondReviewerWithNoFixBeforeIt_IsHandedTheEditAndNotItsPartnersWords()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughACleanReviewWithNoFixAsync(repository);
        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");

        (await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 4, Brief)).Succeeded.ShouldBeTrue();

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();
        var previous = PreviousStepOf(prompt);

        previous.ShouldContain("Changed the reader.", Case.Sensitive);
        prompt.ShouldNotContain(JourneyWords, Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_JourneyReviewerAfterAReviewRound_IsHandedThatRoundsFixAsItAlwaysWas()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughTheJourneyReviewerAsync(repository);
        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");

        // Step 5 again, to read what it is handed: the one Fix since the block's reviews last ran.
        (await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 5, Brief)).Succeeded.ShouldBeTrue();

        var previous = PreviousStepOf(reviewer.Prompts.ShouldHaveSingleItem());

        previous.ShouldContain("Fix words: buffered the reads.", Case.Sensitive);
        previous.ShouldNotContain("<entry step=", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_BlockReviewAfterTwoTestFixes_IsHandedBothOldestFirstAndNeitherInTheThread()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughTestFixesAsync(repository, fixes: 2);
        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");

        (await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 5, Brief)).Succeeded.ShouldBeTrue();

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();
        var previous = PreviousStepOf(prompt);

        var first = previous.IndexOf("FIX-1-WORDS", StringComparison.Ordinal);
        var second = previous.IndexOf("FIX-2-WORDS", StringComparison.Ordinal);

        (first >= 0 && first < second).ShouldBeTrue("both Fixes are handed, the older first");
        previous.ShouldContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
        previous.ShouldContain("<entry step=\"Fix, round 2\">", Case.Sensitive);

        // Handed once, as the previous step, and not again as an earlier round of the thread.
        CountOf("FIX-1-WORDS", prompt).ShouldBe(1);
        CountOf("FIX-2-WORDS", prompt).ShouldBe(1);
        prompt.ShouldNotContain("<review-thread>", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_BlockReviewAfterTwoLongTestFixes_IsHandedPartOfEachNotOnlyTheOlder()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughTestFixesAsync(repository, fixes: 2, padding: new string('x', 25_000));
        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");

        (await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 5, Brief)).Succeeded.ShouldBeTrue();

        var previous = PreviousStepOf(reviewer.Prompts.ShouldHaveSingleItem());

        previous.ShouldContain("FIX-1-WORDS", Case.Sensitive);
        previous.ShouldContain("FIX-2-WORDS", Case.Sensitive);
        CountOf("</entry>", previous).ShouldBe(2);
    }

    [NeedsGitFact]
    public async Task RunAsync_BlockReviewAfterTwoFixesThatFitTogether_CutsNeither()
    {
        using var repository = await TempRepository.NewAsync();

        // The second is longer than half the limit, but the two fit together.
        var run = await ThroughTestFixesAsync(
            repository,
            fixes: 2,
            paddings: [new string('x', 5_000) + "END-OF-FIX", new string('x', 14_000) + "END-OF-FIX"]);
        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");

        (await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 5, Brief)).Succeeded.ShouldBeTrue();

        var previous = PreviousStepOf(reviewer.Prompts.ShouldHaveSingleItem());

        CountOf("END-OF-FIX", previous).ShouldBe(2);
        previous.ShouldNotContain("(...truncated)", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_BlockReviewAfterOneTestFix_IsHandedItsWordsAsTheyAre()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughTestFixesAsync(repository, fixes: 1);
        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");

        (await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 4, Brief)).Succeeded.ShouldBeTrue();

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        PreviousStepOf(prompt).ShouldContain("FIX-1-WORDS", Case.Sensitive);
        prompt.ShouldNotContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
        CountOf("FIX-1-WORDS", prompt).ShouldBe(1);
    }

    [NeedsGitFact]
    public async Task RunAsync_BothReviewersOfARoundAfterTwoFixes_AreHandedBothFixesAndNeitherTheOthersWords()
    {
        using var repository = await TempRepository.NewAsync();

        var (run, journey) = await ThroughTwoFixesAndTheJourneyReviewerAsync(repository);
        var second = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", SecondWords);

        (await new AgentStepRunnerBuilder(new TestAgentRegistry(second), repository.Commits)
            .Build()
            .RunAsync(run, 6, Brief)).Succeeded.ShouldBeTrue();

        var prompts = new[] { journey.Prompts.ShouldHaveSingleItem(), second.Prompts.ShouldHaveSingleItem() };

        foreach (var prompt in prompts)
        {
            var previous = PreviousStepOf(prompt);
            var first = previous.IndexOf("FIX-1-WORDS", StringComparison.Ordinal);
            var last = previous.IndexOf("FIX-2-WORDS", StringComparison.Ordinal);

            (first >= 0 && first < last).ShouldBeTrue("both Fixes are handed, the older first");
            previous.ShouldContain("<entry step=\"Fix, round 1\">", Case.Sensitive);
            previous.ShouldContain("<entry step=\"Fix, round 2\">", Case.Sensitive);
        }

        prompts[0].ShouldNotContain(SecondWords, Case.Sensitive);
        prompts[1].ShouldNotContain(JourneyWords, Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_JourneyReviewAfterARoundWithTwoReviewers_ReadsTheSecondReviewersReviewAsItsOwnInTheThread()
    {
        // A later journey review is handed the earlier round in its thread, where the second
        // reviewer's review is labelled as such and the journey reviewer's keeps its plain label.
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughTheJourneyReviewerAsync(repository);

        run = await RanAsync(repository, run, 6, ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [
                (ReportFindingButton.Name, new
                {
                    bucket = "MUST_FIX",
                    what = "the second reviewer's own problem",
                    file = "src/Reader.cs",
                    line = 2,
                    breaks = "the card asks for buffering",
                }),
                (VerdictButton.Name, new { verdict = "REVISE" }),
            ],
            SecondWords));
        run = await RanAsync(repository, run, 7, ScriptedAgent.Saying("Nothing to fix."));

        // The next round's journey review, placed where the loop would add it: after that Fix.
        var next = run with
        {
            Steps =
            [
                .. run.Steps.Take(8),
                InTheReviews(StepBuilder.Review()).InsertedBy(RunStepOrigin.ReviewLoop, 3).BuildIn(RunStage.Review, id: 100),
                .. run.Steps.Skip(8),
            ],
        };

        var reviewer = ScriptedAgent.Reviewing(AgentStepRunnerBuilder.Buttons, "PASS", "Must fix: none.");

        (await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(next, 8, Brief)).Succeeded.ShouldBeTrue();

        var prompt = reviewer.Prompts.ShouldHaveSingleItem();

        prompt.ShouldContain("Review (second reviewer), round 1", Case.Sensitive);
        prompt.ShouldContain("Review, round 1", Case.Sensitive);
        prompt.ShouldContain("the second reviewer, round 1", Case.Sensitive);
    }

    /// <summary>What a second reviewer's working copy held while it ran, and what it was told.</summary>
    private sealed record Seen(bool PartnerWordsFile, string RecordPage);

    private static async Task<(AgentStepResult Result, Seen Seen)> RunSecondReviewerWatchedAsync(
        TempRepository repository,
        Run run,
        Func<AgentRunRequest, Task<IReadOnlyList<AgentEvent>>>? ending = null)
    {
        var partnerFile = OnDisk(repository, StepFiles.PathOf(run, run.Steps[5].Id, run.Steps[5]));
        var recordFile = OnDisk(repository, RunRecordFile.RelativePathOf(run));
        Seen? seen = null;

        var reviewer = new ScriptedAgent(request =>
        {
            seen = new Seen(File.Exists(partnerFile), File.ReadAllText(recordFile));

            return ending is not null
                ? ending(request)
                : Task.FromResult<IReadOnlyList<AgentEvent>>(
                    [new AgentRunFinished(AgentOutcome.Failed, "It fell over.", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        });

        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 6, Brief);

        return (result, seen!);
    }

    private static Func<AgentRunRequest, Task<IReadOnlyList<AgentEvent>>> Passing => request =>
    {
        ScriptedAgent.Press(AgentStepRunnerBuilder.Buttons, request, VerdictButton.Name, new { verdict = "PASS" });

        return Task.FromResult<IReadOnlyList<AgentEvent>>(
            [new AgentRunFinished(AgentOutcome.Succeeded, "Must fix: none.", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
    };

    private static async Task AssertPartnerWordsFileUntouchedAsync(TempRepository repository, Run run, string wordsBefore)
    {
        var partner = run.Steps[5];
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

    [NeedsGitFact]
    public async Task RunAsync_SecondReviewer_RunsWithoutItsPartnersWordsFileAndLeavesItUntouched()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughTheJourneyReviewerAsync(repository);
        var partnerFile = StepFiles.PathOf(run, run.Steps[5].Id, run.Steps[5]);
        var before = await File.ReadAllTextAsync(OnDisk(repository, partnerFile));

        var (result, seen) = await RunSecondReviewerWatchedAsync(repository, run, Passing);

        result.Succeeded.ShouldBeTrue(result.Detail);
        seen.PartnerWordsFile.ShouldBeFalse("the reviewer could read its partner's words file");

        await AssertPartnerWordsFileUntouchedAsync(repository, run, before);
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondReviewerFails_StillLeavesItsPartnersWordsFileUntouched()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughTheJourneyReviewerAsync(repository);
        var partnerFile = StepFiles.PathOf(run, run.Steps[5].Id, run.Steps[5]);
        var before = await File.ReadAllTextAsync(OnDisk(repository, partnerFile));

        var (result, seen) = await RunSecondReviewerWatchedAsync(repository, run);

        result.Succeeded.ShouldBeFalse();
        seen.PartnerWordsFile.ShouldBeFalse("the reviewer could read its partner's words file");

        await AssertPartnerWordsFileUntouchedAsync(repository, run, before);
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondReviewerThrows_PutsItsPartnersWordsFileBack()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughTheJourneyReviewerAsync(repository);
        var partnerFile = StepFiles.PathOf(run, run.Steps[5].Id, run.Steps[5]);
        var before = await File.ReadAllTextAsync(OnDisk(repository, partnerFile));

        var reviewer = new ScriptedAgent(_ => throw new InvalidOperationException("The agent blew up."));

        await Should.ThrowAsync<InvalidOperationException>(() => new AgentStepRunnerBuilder(new TestAgentRegistry(reviewer), repository.Commits)
            .Build()
            .RunAsync(run, 6, Brief));

        File.Exists(OnDisk(repository, partnerFile)).ShouldBeTrue("the partner's words file was not put back");
        (await File.ReadAllTextAsync(OnDisk(repository, partnerFile))).ShouldBe(before);
        (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondReviewer_SeesItsPartnerRunningWithNoEndingAndTheCommitShowsBoth()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughTheJourneyReviewerAsync(repository);
        var partner = run.Steps[5];

        partner.Detail.ShouldNotBeNullOrEmpty();
        partner.Commit.ShouldNotBeNullOrEmpty();

        var (result, seen) = await RunSecondReviewerWatchedAsync(repository, run, Passing);

        result.Succeeded.ShouldBeTrue(result.Detail);

        // While the reviewer ran: the partner has not ended, so no verdict, sentence or commit is on the page.
        seen.RecordPage.ShouldContain("### 6. review — agent — running", Case.Sensitive);
        seen.RecordPage.ShouldNotContain("### 6. review — agent — succeeded", Case.Sensitive);
        seen.RecordPage.ShouldNotContain(partner.Detail!, Case.Sensitive);
        seen.RecordPage.ShouldNotContain(partner.Commit![..7], Case.Sensitive);

        // The reviewer's own commit holds both endings, as it does for every step.
        var page = await repository.Commits.FileAsync(
            repository.Path, result.Commit!, RunRecordFile.RelativePathOf(run));

        page.ShouldContain("### 6. review — agent — succeeded", Case.Sensitive);
        page.ShouldContain("### 7. review — agent — succeeded", Case.Sensitive);
        page.ShouldContain(partner.Detail!, Case.Sensitive);
        page.ShouldContain(partner.Commit![..7], Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RecordCancelAsync_SecondReviewerStoppedWithItsPartnersWordsMoved_CommitsNoRemovalOfThem()
    {
        // A stop that killed the tool before the step could put the file back leaves it missing,
        // and the cancel commit stages everything.
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughTheJourneyReviewerAsync(repository);
        var partnerFile = StepFiles.PathOf(run, run.Steps[5].Id, run.Steps[5]);
        var before = await File.ReadAllTextAsync(OnDisk(repository, partnerFile));

        File.Delete(OnDisk(repository, partnerFile));

        var runner = new AgentStepRunnerBuilder(new TestAgentRegistry(ScriptedAgent.Saying("")), repository.Commits).Build();

        var commit = await runner.RecordCancelAsync(run, 6);

        commit.ShouldNotBeNull();

        var changed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-status", "--format=", commit]);

        changed.StandardOutput.ShouldNotContain(partnerFile, Case.Sensitive);
        File.Exists(OnDisk(repository, partnerFile)).ShouldBeTrue();
        (await File.ReadAllTextAsync(OnDisk(repository, partnerFile))).ShouldBe(before);
    }

    [NeedsGitFact]
    public async Task RunAsync_FixAfterARoundWithTwoReviewers_IsHandedBothReviewersWordsLabelledByRole()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughTheJourneyReviewerAsync(repository);

        run = await RanAsync(repository, run, 6, ScriptedAgent.Pressing(
            AgentStepRunnerBuilder.Buttons,
            [
                (ReportFindingButton.Name, new
                {
                    bucket = "MUST_FIX",
                    what = "the second reviewer's own problem",
                    file = "src/Reader.cs",
                    line = 2,
                    breaks = "the card asks for buffering",
                }),
                (VerdictButton.Name, new { verdict = "REVISE" }),
            ],
            SecondWords));

        var fixer = ScriptedAgent.Saying("Nothing to fix.");

        (await new AgentStepRunnerBuilder(new TestAgentRegistry(fixer), repository.Commits)
            .Build()
            .RunAsync(run, 7, Brief)).Succeeded.ShouldBeTrue();

        var prompt = fixer.Prompts.ShouldHaveSingleItem();

        var journey = prompt.IndexOf("<review reviewer=\"the reviewer\">", StringComparison.Ordinal);
        var second = prompt.IndexOf("<review reviewer=\"the second reviewer\">", StringComparison.Ordinal);

        (journey >= 0 && journey < second).ShouldBeTrue("both reviews are handed, the reviewer's first");
        prompt.IndexOf(JourneyWords, StringComparison.Ordinal).ShouldBeGreaterThan(journey);
        prompt.IndexOf(SecondWords, StringComparison.Ordinal).ShouldBeGreaterThan(second);

        // Each is handed once, under its role, and not again in the thread.
        CountOf(JourneyWords, prompt).ShouldBe(1);
        CountOf(SecondWords, prompt).ShouldBe(1);
        prompt.ShouldContain("two fresh reviewers have read the change", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondReviewerPressesOnTheSecondAsk_EndsWithItsVerdictAndSaysSo()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughACleanReviewWithNoFixAsync(repository);
        var agent = ScriptedAgent.AskedAgain(AgentStepRunnerBuilder.Buttons, [(VerdictButton.Name, new { verdict = "PASS" })]);
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, 4, Brief);

        result.Succeeded.ShouldBeTrue(result.Detail);
        result.Verdict.ShouldBe(ReviewVerdict.Pass);
        result.Detail.ShouldContain("The answer came on a second ask.", Case.Sensitive);

        agent.Requests.Count.ShouldBe(2);
        agent.Requests[1].ResumeSessionId.ShouldBe("session");
        agent.Requests[1].ButtonsAddress.ShouldBe(agent.Requests[0].ButtonsAddress);
        agent.Requests[1].Prompt.ShouldBe(AgentPrompts.AnswerMissing(RunStepKind.Review, findingButtons: true));
    }

    [NeedsGitFact]
    public async Task RunAsync_SecondReviewerPressesNothingOnTheSecondAskEither_FailsAfterTwoRequests()
    {
        using var repository = await TempRepository.NewAsync();

        var run = await ThroughACleanReviewWithNoFixAsync(repository);
        var agent = ScriptedAgent.AskedAgain(AgentStepRunnerBuilder.Buttons, []);
        var result = await new AgentStepRunnerBuilder(new TestAgentRegistry(agent), repository.Commits)
            .Build()
            .RunAsync(run, 4, Brief);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("the reviewer finished without giving a verdict", Case.Sensitive);
        agent.Requests.Count.ShouldBe(2);
    }
}
