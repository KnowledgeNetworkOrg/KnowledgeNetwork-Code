using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning;

/// <summary>
/// What happens to a person's answer: it becomes the step's words, sealed by a commit.
/// </summary>
/// <remarks>
/// The same path an agent's words take (<c>ADR-007-step-words-live-in-files.md</c> §6), checked with
/// real git because what ends up in the commit is the whole subject. The words of a person's step
/// are the only handover it has, so a file that could not be written means the answer was not taken.
/// </remarks>
public sealed class PersonStepRunnerTests
{
    [NeedsGitFact]
    public async Task AnswerAsync_WaitingPersonStep_SealsTheWordsInTheStepFile()
    {
        using var repository = await TempRepository.NewAsync();

        var runner = New(repository);
        var run = WaitingRun(repository.Path);

        var result = await runner.AnswerAsync(run, 2, "Looks good.\nGo ahead.", CancellationToken.None);

        result.Succeeded.ShouldBeTrue();
        result.Commit.ShouldNotBeNull();

        var filed = await repository.Commits.FileAsync(
            repository.Path, result.Commit!, ".kncode/runs/a3f21b9c/007-approve-person.md");

        filed.ShouldBe("Looks good.\nGo ahead.");

        // The record rides in the same commit, rebuilt before it as it is before every step's.
        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        committed.StandardOutput.ShouldContain(".kncode/runs/a3f21b9c.md", Case.Sensitive);
        committed.StandardOutput.ShouldContain(".kncode/runs/a3f21b9c/007-approve-person.md", Case.Sensitive);

        // The words are the step's file, not the message: the message stays readable as a shape.
        (await repository.MessageOfHeadAsync()).ShouldNotContain("Looks good.", Case.Sensitive);
        (await repository.MessageOfHeadAsync()).ShouldStartWith("Approve #42", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task AnswerAsync_Always_WritesEveryTrailerButAgent()
    {
        // The step's own facts, and nothing invented: a person's step has no agent and no session,
        // and an empty trailer would record what never happened.
        using var repository = await TempRepository.NewAsync();

        var runner = New(repository);
        var run = WaitingRun(repository.Path);
        var before = await repository.Commits.HeadAsync(repository.Path);

        var result = await runner.AnswerAsync(run, 2, "Go ahead.", CancellationToken.None);

        var trailers = await repository.TrailersOfHeadAsync();

        trailers["Run-Id"].ShouldBe(run.Id);
        trailers["Step"].ShouldBe("approve");
        trailers["Step-Id"].ShouldBe("7");
        trailers["Step-Position"].ShouldBe("2");
        trailers["Step-Base"].ShouldBe(before);
        trailers["Card"].ShouldBe("someone/some-repo#42");
        trailers["Outcome"].ShouldBe("succeeded");

        trailers.ContainsKey("Agent").ShouldBeFalse();
        trailers.ContainsKey("Session").ShouldBeFalse();

        result.Commit.ShouldNotBeNull();
    }

    [NeedsGitFact]
    public async Task AnswerAsync_WorkingCopyAlreadyChanged_LeavesThoseFilesAlone()
    {
        // The answer is a person's words, not a change the run made. Sweeping up whatever else the
        // working copy holds would attribute it to a step that never claimed it.
        using var repository = await TempRepository.NewAsync();

        var runner = New(repository);
        var run = WaitingRun(repository.Path);

        await repository.WriteAsync("stray.txt", "nobody claimed this");

        var result = await runner.AnswerAsync(run, 2, "Go ahead.", CancellationToken.None);

        result.Succeeded.ShouldBeTrue();

        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        committed.StandardOutput.ShouldNotContain("stray.txt", Case.Sensitive);
        (await repository.Commits.AnythingChangedAsync(repository.Path)).ShouldBeTrue();
    }

    [NeedsGitFact]
    public async Task AnswerAsync_FileCannotBeWritten_RefusesAndCommitsNothing()
    {
        // Unlike an agent's words, a person's answer is the whole step: a file that could not be
        // written means the answer was not taken at all, and the run stays waiting.
        using var repository = await TempRepository.NewAsync();

        var runner = New(repository);
        var run = WaitingRun(repository.Path);

        // A directory standing where the file goes is the portable way to make the write fail.
        Directory.CreateDirectory(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c", "007-approve-person.md"));

        var result = await runner.AnswerAsync(run, 2, "Go ahead.", CancellationToken.None);

        result.Succeeded.ShouldBeFalse();
        result.Commit.ShouldBeNull();
        result.Detail.ShouldContain("could not be written", Case.Sensitive);

        // Nothing was committed, so the branch is exactly where it was.
        (await repository.CommitCountAsync()).ShouldBe(1);

        // And the run's record was not rewritten either: a record saying the step succeeded must
        // never exist on the strength of an answer that was not taken.
        File.Exists(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c.md")).ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task AnswerAsync_CommitFails_PutsTheWaitingRecordBack()
    {
        // The commit is what seals the answer. When it fails, the record must not be left saying the
        // step succeeded: it was rebuilt for a commit that never happened, and a co-reviewer reading
        // the branch mid-wait has to find what the board says — still waiting.
        using var repository = await TempRepository.NewAsync();

        var runner = New(repository);
        var run = WaitingRun(repository.Path);

        // A held index lock is the portable way to make git refuse to commit.
        await repository.WriteAsync(".git/index.lock", "");

        var result = await runner.AnswerAsync(run, 2, "Go ahead.", CancellationToken.None);

        result.Succeeded.ShouldBeFalse();
        result.Commit.ShouldBeNull();
        result.Detail.ShouldContain("could not be committed", Case.Sensitive);

        // Nothing was committed, so the branch is exactly where it was.
        (await repository.CommitCountAsync()).ShouldBe(1);

        var record = await File.ReadAllTextAsync(
            Path.Combine(repository.Path, ".kncode", "runs", "a3f21b9c.md"));

        record.ShouldContain("approve — person — waiting", Case.Sensitive);
        record.ShouldNotContain("succeeded", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task AnswerAsync_WorkingCopyIsGone_Refuses()
    {
        // A waiting run's folder can be cleaned up between the stop and the answer. Reading its head
        // is the first git call, and it has to come back as a refusal the endpoint can hand on
        // rather than an exception — the run is still waiting either way, and the person can send
        // again once the folder is back.
        using var repository = await TempRepository.NewAsync();

        var runner = New(repository);
        var run = WaitingRun(repository.Path);

        // Its git folder is what makes the copy a working copy. Moved rather than deleted because
        // git marks its objects read-only, which Windows refuses to remove.
        Directory.Move(
            Path.Combine(repository.Path, ".git"),
            Path.Combine(repository.Path, ".git-removed"));

        var result = await runner.AnswerAsync(run, 2, "Go ahead.", CancellationToken.None);

        result.Succeeded.ShouldBeFalse();
        result.Commit.ShouldBeNull();
        result.Detail.ShouldContain("could not be read", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task AnswerAsync_Always_StampsTheFinishedStepFromTheRunnersClock()
    {
        // The record is what a person reads to see when the step ended, so its time has to come from
        // the runner's one clock rather than the machine's.
        using var repository = await TempRepository.NewAsync();

        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var runner = new PersonStepRunner(
            repository.Commits,
            new RunRecordFile(NullLogger<RunRecordFile>.Instance),
            NullLogger<PersonStepRunner>.Instance,
            time: time);

        var run = WaitingRun(repository.Path).WithStep(2, step => step with { StartedAt = time.GetUtcNow() });

        var result = await runner.AnswerAsync(run, 2, "Go ahead.", CancellationToken.None);

        result.Succeeded.ShouldBeTrue();

        var record = await File.ReadAllTextAsync(
            Path.Combine(repository.Path, ".kncode", "runs", "a3f21b9c.md"));

        record.ShouldContain("03:04–03:04 UTC (0.0s)", Case.Sensitive);
    }

    [Fact]
    public async Task AnswerAsync_NoWorkingCopy_Refuses()
    {
        // A run waiting at a person's step always has one — prepare made it — so this is a refusal
        // rather than a failure, and git is never asked anything.
        var runner = new PersonStepRunner(
            new PretendCommits(),
            new RunRecordFile(NullLogger<RunRecordFile>.Instance),
            NullLogger<PersonStepRunner>.Instance);

        var result = await runner.AnswerAsync(WaitingRun(null), 2, "Go ahead.", CancellationToken.None);

        result.Succeeded.ShouldBeFalse();
        result.Detail.ShouldContain("working copy", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task AnswerAsync_DropAtALockedFilesDecision_PutsTheHeldFilesBackInTheAnswersCommit()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "Rules"]);

        var basis = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");
        await repository.WriteAsync("docs/ADR-014.md", "a new decision\n");
        await repository.WriteAsync("src/reader.cs", "code\n");

        var held = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #42",
            StageEverything = true,
            Trailers = [new("Held", "CLAUDE.md"), new("Held", "docs/ADR-014.md"), new("Outcome", "succeeded")],
        });

        var runner = NewGuarded(repository);
        var run = LockedFilesDecisionRun(repository.Path, held, basis);

        var result = await runner.AnswerAsync(run, 3, "", CancellationToken.None, DecideAnswer.Drop);

        result.Succeeded.ShouldBeTrue();
        (await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md"))).ShouldBe("rules\n");
        File.Exists(Path.Combine(repository.Path, "docs", "ADR-014.md")).ShouldBeFalse();

        var committed = await repository.Git.RunAsync(repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        committed.StandardOutput.ShouldContain("CLAUDE.md", Case.Sensitive);
        committed.StandardOutput.ShouldContain("docs/ADR-014.md", Case.Sensitive);
        committed.StandardOutput.ShouldNotContain("src/reader.cs", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task AnswerAsync_AllowForOneHeldFileAndDropForAnother_RestoresOnlyTheDroppedOne()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.WriteAsync("docs/ADR-014.md", "a decision\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The base"]);

        var basis = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");
        await repository.WriteAsync("docs/ADR-014.md", "the run's decision\n");

        var held = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #42",
            StageEverything = true,
            Trailers = [new("Held", "CLAUDE.md"), new("Held", "docs/ADR-014.md"), new("Outcome", "succeeded")],
        });

        var run = LockedFilesDecisionRun(repository.Path, held, basis);

        var result = await NewGuarded(repository).AnswerAsync(
            run,
            3,
            "",
            CancellationToken.None,
            DecideAnswer.ContinueWithFeedback,
            [
                new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Allow },
                new HeldFileAnswer { File = "docs/ADR-014.md", Answer = DecideAnswer.Drop },
            ]);

        result.Succeeded.ShouldBeTrue(result.Detail);
        (await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md")))
            .ShouldBe("rules, rewritten\n");
        (await File.ReadAllTextAsync(Path.Combine(repository.Path, "docs", "ADR-014.md")))
            .ShouldBe("a decision\n");

        var committed = await repository.Git.RunAsync(repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        committed.StandardOutput.ShouldContain("docs/ADR-014.md", Case.Sensitive);
        committed.StandardOutput.ShouldNotContain("CLAUDE.md", Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task AnswerAsync_AllowAndDropAtAJoinedPause_TheRealGuardHoldsNeitherFileAgain()
    {
        // The answer's commit and each concern's answer, recorded together as the coordinator records
        // them, are what the guard reads an Allow from: neither file is held after the answer.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(LockedFiles.ListPath, "[locked]\nCLAUDE.md\ndocs/ADR-*.md\n");
        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.WriteAsync("docs/ADR-014.md", "a decision\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The base"]);

        var basis = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");
        await repository.WriteAsync("docs/ADR-014.md", "the run's decision\n");

        var held = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #42",
            StageEverything = true,
            Trailers = [new("Held", "CLAUDE.md"), new("Held", "docs/ADR-014.md"), new("Outcome", "succeeded")],
        });

        var guard = new LockedFilesGuard(repository.Git);
        var run = LockedFilesDecisionRun(repository.Path, held, basis)
            .WithStep(3, step => step with
            {
                Concerns =
                [
                    new PauseConcern { Id = "4.1", Kind = PauseConcernKind.LockedFiles, Sentence = "", File = "CLAUDE.md" },
                    new PauseConcern { Id = "4.2", Kind = PauseConcernKind.LockedFiles, Sentence = "", File = "docs/ADR-014.md" },
                ],
            });

        (await guard.UnallowedAsync(repository.Path, run, "")).Order().ShouldBe(["CLAUDE.md", "docs/ADR-014.md"]);

        var result = await NewGuarded(repository).AnswerAsync(
            run,
            3,
            "",
            CancellationToken.None,
            DecideAnswer.ContinueWithFeedback,
            [
                new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Allow },
                new HeldFileAnswer { File = "docs/ADR-014.md", Answer = DecideAnswer.Drop },
            ]);

        result.Succeeded.ShouldBeTrue(result.Detail);

        var answered = run.WithStep(3, step => step with
        {
            State = RunStepState.Succeeded,
            Commit = result.Commit,
            Decision = DecideAnswer.ContinueWithFeedback,
            Concerns =
            [
                step.Concerns![0] with { Answer = DecideAnswer.Allow },
                step.Concerns![1] with { Answer = DecideAnswer.Drop },
            ],
        });

        (await guard.UnallowedAsync(repository.Path, answered, "")).ShouldBeEmpty();
    }

    [NeedsGitFact]
    public async Task AnswerAsync_DropBeforeLand_RestoresTheFilesTheDecisionStores()
    {
        // Land's decision has no held step before it, so its own stored list is what Drop reads.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.WriteAsync("docs/ADR-014.md", "a decision\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The base"]);

        var basis = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");
        await repository.WriteAsync("docs/ADR-014.md", "the run's decision\n");

        var run = LockedFilesDecisionRun(repository.Path, "unused", basis)
            .WithStep(2, step => step with { Commit = null })
            .WithStep(3, step => step with { HeldFiles = ["CLAUDE.md", "docs/ADR-014.md"] });

        var result = await NewGuarded(repository).AnswerAsync(
            run, 3, "", CancellationToken.None, DecideAnswer.Drop);

        result.Succeeded.ShouldBeTrue();
        (await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md"))).ShouldBe("rules\n");
        (await File.ReadAllTextAsync(Path.Combine(repository.Path, "docs", "ADR-014.md")))
            .ShouldBe("a decision\n");
    }

    [NeedsGitFact]
    public async Task AnswerAsync_DropAfterAnAllowAndALaterChange_RestoresTheAllowedContent()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The base"]);

        var basis = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        await repository.WriteAsync("CLAUDE.md", "rules, allowed\n");
        var allowed = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #42",
            StageEverything = true,
        });

        await repository.WriteAsync("CLAUDE.md", "rules, changed after the allow\n");
        var later = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "A later change",
            StageEverything = true,
        });

        var run = WaitingRun(repository.Path) with
        {
            BaseCommit = basis,
            Steps =
            [
                StepBuilder.Prepare().Build(),
                StepBuilder.Plan().Build(),
                StepBuilder.Edit().Build() with { State = RunStepState.Succeeded, Commit = allowed },
                StepBuilder.Approve().Build() with
                {
                    Origin = RunStepOrigin.LockedFiles,
                    Decision = DecideAnswer.Allow,
                    Commit = allowed,
                    HeldFiles = ["CLAUDE.md"],
                },
                StepBuilder.Edit().Build() with { State = RunStepState.Succeeded, Commit = later },
                StepBuilder.Approve().Build() with
                {
                    Origin = RunStepOrigin.LockedFiles,
                    Decision = DecideAnswer.Drop,
                    HeldFiles = ["CLAUDE.md"],
                },
                StepBuilder.Land().Build(),
            ],
            NextStepId = 8,
        };

        var result = await NewGuarded(repository).AnswerAsync(
            run, 5, "", CancellationToken.None, DecideAnswer.Drop);

        result.Succeeded.ShouldBeTrue();
        (await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md")))
            .ShouldBe("rules, allowed\n");
    }

    [NeedsGitFact]
    public async Task AnswerAsync_AllowAtALockedFilesDecision_LeavesTheHeldFiles()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");

        var held = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #42",
            StageEverything = true,
            Trailers = [new("Held", "CLAUDE.md"), new("Outcome", "succeeded")],
        });

        var result = await NewGuarded(repository).AnswerAsync(
            LockedFilesDecisionRun(repository.Path, held), 3, "", CancellationToken.None, DecideAnswer.Allow);

        result.Succeeded.ShouldBeTrue();
        (await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md"))).ShouldBe("rules, rewritten\n");
    }

    [NeedsGitFact]
    public async Task AnswerAsync_DropWithNoGuard_Refuses()
    {
        using var repository = await TempRepository.NewAsync();

        var result = await New(repository).AnswerAsync(
            LockedFilesDecisionRun(repository.Path, "abc"), 3, "", CancellationToken.None, DecideAnswer.Drop);

        result.Succeeded.ShouldBeFalse();
    }

    [NeedsGitFact]
    public async Task AnswerAsync_DropWhenTheStepNamesNoHeldFiles_Refuses()
    {
        // Dropping nothing would push the change under a sentence that says it was dropped.
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("CLAUDE.md", "rules, rewritten\n");

        var unmarked = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Change #42",
            StageEverything = true,
            Trailers = [new("Outcome", "succeeded")],
        });

        var result = await NewGuarded(repository).AnswerAsync(
            LockedFilesDecisionRun(repository.Path, unmarked), 3, "", CancellationToken.None, DecideAnswer.Drop);

        result.Succeeded.ShouldBeFalse();
        (await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md"))).ShouldBe("rules, rewritten\n");
    }

    [NeedsGitFact]
    public async Task AnswerAsync_DropAfterAReviewsCommitApart_PutsTheReviewsOwnVersionBack()
    {
        // A Review's stray edit to a locked file is committed apart, and that commit is the step's
        // recorded commit. Drop reads the held file from its trailers and restores it from the
        // commit's parent — the review's own commit — so the stray edit is undone and only what the
        // run had at the review stays (ADR-013 §5).
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "Rules"]);

        var basis = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        // The review's own commit: its record and words only, so CLAUDE.md is as the run had it.
        var own = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Review #42",
            StageEverything = false,
        });

        // The commit apart: the reviewer's stray edit to the locked file, named in the Held trailer.
        await repository.WriteAsync("CLAUDE.md", "rules, rewritten by the review\n");
        var apart = await repository.Commits.WriteAsync(new StepCommitRequest
        {
            Directory = repository.Path,
            Subject = "Files left by the review #42",
            StageEverything = false,
            AlsoStage = ["CLAUDE.md"],
            Trailers = [new("Held", "CLAUDE.md"), new("Outcome", "succeeded")],
        });

        var result = await NewGuarded(repository).AnswerAsync(
            ReviewDecisionRun(repository.Path, apart, basis), 3, "", CancellationToken.None, DecideAnswer.Drop);

        result.Succeeded.ShouldBeTrue();
        (await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md"))).ShouldBe("rules\n");

        // The premise: the parent the drop restores from is the review's own commit.
        var parent = await repository.Git.RunAsync(
            repository.Path, ["rev-parse", $"{apart}^1"]);

        parent.StandardOutput.Trim().ShouldBe(own);
    }

    private static PersonStepRunner NewGuarded(TempRepository repository) =>
        new(
            repository.Commits,
            new RunRecordFile(NullLogger<RunRecordFile>.Instance),
            NullLogger<PersonStepRunner>.Instance,
            new LockedFilesGuard(repository.Git));

    /// <summary>Prepare, Plan, an Edit whose commit held locked files, its locked-files decision at 3, then Land.</summary>
    /// <remarks>
    /// The workflow builder makes the five steps. The held commit and its step's state are set on top,
    /// because no builder sets a state or a commit; the Approve step is renamed and given its origin
    /// in place, as the decision.
    /// </remarks>
    private static Run LockedFilesDecisionRun(string directory, string heldCommit, string? baseCommit = null)
    {
        var steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Edit,
            RunStepKind.Approve,
            RunStepKind.Land)).ToList();

        steps[2] = steps[2] with { State = RunStepState.Succeeded, Commit = heldCommit };
        steps[3] = steps[3] with { Origin = RunStepOrigin.LockedFiles, Name = "Decide" };

        return WaitingRun(directory) with { Steps = steps, NextStepId = 6, BaseCommit = baseCommit };
    }

    /// <summary>Prepare, Plan, a Review whose commit apart held a locked file, its decision at 3, then Land.</summary>
    /// <remarks>
    /// The workflow builder makes the five steps. The held commit and its step's state are set on top,
    /// because no builder sets a state or a commit; the Approve step is renamed and given its origin
    /// in place, as the decision.
    /// </remarks>
    private static Run ReviewDecisionRun(string directory, string heldCommit, string? baseCommit = null)
    {
        var steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Review,
            RunStepKind.Approve,
            RunStepKind.Land)).ToList();

        steps[2] = steps[2] with { State = RunStepState.Succeeded, Commit = heldCommit };
        steps[3] = steps[3] with { Origin = RunStepOrigin.LockedFiles, Name = "Decide" };

        return WaitingRun(directory) with { Steps = steps, NextStepId = 6, BaseCommit = baseCommit };
    }

    private static PersonStepRunner New(TempRepository repository) =>
        new(
            repository.Commits,
            new RunRecordFile(NullLogger<RunRecordFile>.Instance),
            NullLogger<PersonStepRunner>.Instance);

    /// <summary>
    /// A run sitting at its approve step: prepare, plan, the gate at position 2, then the rest. No
    /// branch, because the throwaway repository has no remote to push one to.
    /// </summary>
    /// <remarks>
    /// The gate's identity is 7, deliberately not its position plus one: a step keeps its identity
    /// through inserts and drops, so a run that has been redrawn has gaps. The file the answer lands
    /// in is named by that identity, which is what this run proves (#374). The builder numbers a
    /// step by its position, so the identity is set on the built run.
    /// </remarks>
    private static Run WaitingRun(string? directory)
    {
        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Approve(),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .ForCard(42, "The approval gate")
            .InDirectory(directory)
            .Build();

        return run.WithStep(2, step => step with { Id = 7 }) with { NextStepId = 8 };
    }
}
