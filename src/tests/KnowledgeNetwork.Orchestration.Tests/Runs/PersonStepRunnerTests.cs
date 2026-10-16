using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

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

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Commit);

        var filed = await repository.Commits.FileAsync(
            repository.Path, result.Commit!, ".kncode/runs/a3f21b9c/007-approve-person.md");

        Assert.Equal("Looks good.\nGo ahead.", filed);

        // The record rides in the same commit, rebuilt before it as it is before every step's.
        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        Assert.Contains(".kncode/runs/a3f21b9c.md", committed.StandardOutput);
        Assert.Contains(".kncode/runs/a3f21b9c/007-approve-person.md", committed.StandardOutput);

        // The words are the step's file, not the message: the message stays readable as a shape.
        Assert.DoesNotContain("Looks good.", await repository.MessageOfHeadAsync());
        Assert.StartsWith("Approve #42", await repository.MessageOfHeadAsync());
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

        Assert.Equal(run.Id, trailers["Run-Id"]);
        Assert.Equal("approve", trailers["Step"]);
        Assert.Equal("7", trailers["Step-Id"]);
        Assert.Equal("2", trailers["Step-Position"]);
        Assert.Equal(before, trailers["Step-Base"]);
        Assert.Equal("someone/some-repo#42", trailers["Card"]);
        Assert.Equal("succeeded", trailers["Outcome"]);

        Assert.False(trailers.ContainsKey("Agent"));
        Assert.False(trailers.ContainsKey("Session"));

        Assert.NotNull(result.Commit);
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

        Assert.True(result.Succeeded);

        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        Assert.DoesNotContain("stray.txt", committed.StandardOutput);
        Assert.True(await repository.Commits.AnythingChangedAsync(repository.Path));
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

        Assert.False(result.Succeeded);
        Assert.Null(result.Commit);
        Assert.Contains("could not be written", result.Detail);

        // Nothing was committed, so the branch is exactly where it was.
        Assert.Equal(1, await repository.CommitCountAsync());

        // And the run's record was not rewritten either: a record saying the step succeeded must
        // never exist on the strength of an answer that was not taken.
        Assert.False(File.Exists(Path.Combine(
            repository.Path, ".kncode", "runs", "a3f21b9c.md")));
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

        Assert.False(result.Succeeded);
        Assert.Null(result.Commit);
        Assert.Contains("could not be committed", result.Detail);

        // Nothing was committed, so the branch is exactly where it was.
        Assert.Equal(1, await repository.CommitCountAsync());

        var record = await File.ReadAllTextAsync(
            Path.Combine(repository.Path, ".kncode", "runs", "a3f21b9c.md"));

        Assert.Contains("approve — person — waiting", record);
        Assert.DoesNotContain("succeeded", record);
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

        Assert.False(result.Succeeded);
        Assert.Null(result.Commit);
        Assert.Contains("could not be read", result.Detail);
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

        Assert.False(result.Succeeded);
        Assert.Contains("working copy", result.Detail);
    }

    [NeedsGitFact]
    public async Task AnswerAsync_DropAtALockedFilesDecision_PutsTheHeldFilesBackInTheAnswersCommit()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "Rules"]);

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
        var run = LockedFilesDecisionRun(repository.Path, held);

        var result = await runner.AnswerAsync(run, 3, "", CancellationToken.None, DecideAnswer.Drop);

        Assert.True(result.Succeeded);
        Assert.Equal("rules\n", await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md")));
        Assert.False(File.Exists(Path.Combine(repository.Path, "docs", "ADR-014.md")));

        var committed = await repository.Git.RunAsync(repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        Assert.Contains("CLAUDE.md", committed.StandardOutput);
        Assert.Contains("docs/ADR-014.md", committed.StandardOutput);
        Assert.DoesNotContain("src/reader.cs", committed.StandardOutput);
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

        Assert.True(result.Succeeded);
        Assert.Equal("rules, rewritten\n", await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md")));
    }

    [NeedsGitFact]
    public async Task AnswerAsync_DropWithNoGuard_Refuses()
    {
        using var repository = await TempRepository.NewAsync();

        var result = await New(repository).AnswerAsync(
            LockedFilesDecisionRun(repository.Path, "abc"), 3, "", CancellationToken.None, DecideAnswer.Drop);

        Assert.False(result.Succeeded);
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

        Assert.False(result.Succeeded);
        Assert.Equal("rules, rewritten\n", await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md")));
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
            ReviewDecisionRun(repository.Path, apart), 3, "", CancellationToken.None, DecideAnswer.Drop);

        Assert.True(result.Succeeded);
        Assert.Equal("rules\n", await File.ReadAllTextAsync(Path.Combine(repository.Path, "CLAUDE.md")));

        // The premise: the parent the drop restores from is the review's own commit.
        var parent = await repository.Git.RunAsync(
            repository.Path, ["rev-parse", $"{apart}^1"]);

        Assert.Equal(own, parent.StandardOutput.Trim());
    }

    private static PersonStepRunner NewGuarded(TempRepository repository) =>
        new(
            repository.Commits,
            new RunRecordFile(NullLogger<RunRecordFile>.Instance),
            NullLogger<PersonStepRunner>.Instance,
            new LockedFilesGuard(repository.Git));

    /// <summary>Prepare, Plan, an Edit whose commit held locked files, its locked-files decision at 3, then Land.</summary>
    private static Run LockedFilesDecisionRun(string directory, string heldCommit)
    {
        var steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Edit,
            RunStepKind.Approve,
            RunStepKind.Land)).ToList();

        steps[2] = steps[2] with { State = RunStepState.Succeeded, Commit = heldCommit };
        steps[3] = steps[3] with { Origin = RunStepOrigin.LockedFiles, Name = "Decide" };

        return WaitingRun(directory) with { Steps = steps, NextStepId = 6 };
    }

    /// <summary>Prepare, Plan, a Review whose commit apart held a locked file, its decision at 3, then Land.</summary>
    private static Run ReviewDecisionRun(string directory, string heldCommit)
    {
        var steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Review,
            RunStepKind.Approve,
            RunStepKind.Land)).ToList();

        steps[2] = steps[2] with { State = RunStepState.Succeeded, Commit = heldCommit };
        steps[3] = steps[3] with { Origin = RunStepOrigin.LockedFiles, Name = "Decide" };

        return WaitingRun(directory) with { Steps = steps, NextStepId = 6 };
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
    /// in is named by that identity, which is what this run proves (#374).
    /// </remarks>
    private static Run WaitingRun(string? directory)
    {
        var steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare,
            RunStepKind.Plan,
            RunStepKind.Approve,
            RunStepKind.Edit,
            RunStepKind.Land)).ToList();

        steps[2] = steps[2] with { Id = 7 };

        return new Run
        {
            Id = "a3f21b9c",
            Repository = "someone/some-repo",
            CardNumber = 42,
            CardTitle = "The approval gate",
            StartedAt = DateTimeOffset.UtcNow,
            Steps = steps,
            NextStepId = 8,
            Directory = directory,
        };
    }
}
