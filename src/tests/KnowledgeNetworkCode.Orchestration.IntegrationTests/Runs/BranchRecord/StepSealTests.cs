using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.BranchRecord;

/// <summary>
/// The commit a seal writes, read back by git: the subject, the trailer order and the files it
/// carries.
/// </summary>
public sealed class StepSealTests
{
    [NeedsGitFact]
    public async Task CommitAsync_RecordAndWordsFile_AreBothInTheCommitGitReads()
    {
        using var repository = await TempRepository.NewAsync();

        var run = RunBuilder.Usual().InDirectory(repository.Path).OnBranch("run/31-the-title").Build();
        var step = run.Steps[1];
        var stepBase = await repository.Commits.HeadAsync(repository.Path);
        var wordsFile = StepFiles.PathOf(run, step.Id, step);

        var record = new RunRecordFile(NullLogger<RunRecordFile>.Instance);
        await record.WriteAsync(run, repository.Path, CancellationToken.None);
        await StepFiles.WriteAsync(repository.Path, wordsFile, "The step's words.", CancellationToken.None);

        var seal = new StepSeal(repository.Commits, record, NullLogger<StepSeal>.Instance);

        var commit = await seal.CommitAsync(
            new StepSealRequest
            {
                Run = run,
                Step = step,
                Position = 1,
                StepBase = stepBase,
                Directory = repository.Path,
                Verb = "Change",
                Outcome = StepOutcome.Succeeded,
                WordsFile = wordsFile,
            },
            CancellationToken.None);

        commit.ShouldNotBeNull();

        var message = await repository.MessageOfHeadAsync();

        message.ShouldStartWith("Change #31 — The agent steps", Case.Sensitive);
        message.IndexOf("Run-Id:", StringComparison.Ordinal)
            .ShouldBeLessThan(message.IndexOf("Outcome:", StringComparison.Ordinal));

        var trailers = await repository.TrailersOfHeadAsync();

        trailers["Run-Id"].ShouldBe(run.Id);
        trailers["Step"].ShouldBe(step.Name.ToLowerInvariant());
        trailers["Outcome"].ShouldBe("succeeded");

        var committed = await repository.Git.RunAsync(
            repository.Path, ["show", "--name-only", "--format=", "HEAD"]);

        committed.StandardOutput.ShouldContain(RunRecordFile.RelativePathOf(run), Case.Sensitive);
        committed.StandardOutput.ShouldContain(wordsFile, Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task CommitAsync_EveryOptionalTrailer_KeepsTheOrderGitReads()
    {
        using var repository = await TempRepository.NewAsync();

        var run = RunBuilder.Usual()
            .InDirectory(repository.Path)
            .OnBranch("run/31-the-title")
            .OnBoardItem("PVTI_test")
            .Build();
        var step = run.Steps[1];
        var stepBase = await repository.Commits.HeadAsync(repository.Path);

        var record = new RunRecordFile(NullLogger<RunRecordFile>.Instance);
        await record.WriteAsync(run, repository.Path, CancellationToken.None);

        var seal = new StepSeal(repository.Commits, record, NullLogger<StepSeal>.Instance);

        var commit = await seal.CommitAsync(
            new StepSealRequest
            {
                Run = run,
                Step = step,
                Position = 1,
                StepBase = stepBase,
                Directory = repository.Path,
                Verb = "Change",
                Outcome = StepOutcome.Succeeded,
                Agent = "opencode 2.1.4",
                Session = "session-1",

                // Attempt 2 makes Cause "person", so the pair is exercised rather than absent.
                Attempt = 2,
                Held = ["CLAUDE.md", "docs/ADR-014-new.md"],
            },
            CancellationToken.None);

        commit.ShouldNotBeNull();

        (await repository.TrailerKeysOfHeadAsync()).ShouldBe(
        [
            "Run-Id",
            "Step",
            "Step-Id",
            "Step-Position",
            "Step-Base",
            "Card",
            "Board-Item",
            "Agent",
            "Session",
            "Attempt",
            "Cause",
            "Held",
            "Held",
            "Outcome",
        ]);
    }
}
