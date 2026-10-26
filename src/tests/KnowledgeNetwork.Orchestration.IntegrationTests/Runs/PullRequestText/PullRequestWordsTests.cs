using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.PullRequestText;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.PullRequestText;

/// <summary>
/// The words a run's pull request carries where a real guard and a real working copy meet.
/// </summary>
public sealed partial class PullRequestWordsTests
{
    [NeedsGitFact]
    public async Task Body_AHeldLockedFile_IsNamedWhileUnansweredAndTheSectionGoesAfterAnAllow()
    {
        using var repository = await TempRepository.NewAsync();

        await repository.WriteAsync(LockedFiles.ListPath, "[locked]\nCLAUDE.md\n");
        await repository.WriteAsync("CLAUDE.md", "rules\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The list"]);

        var basis = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        await repository.WriteAsync("CLAUDE.md", "rules, changed\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "A step's change"]);

        var answer = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD"])).StandardOutput.Trim();

        var run = BareRun(RunStepKind.Prepare, RunStepKind.Approve, RunStepKind.Land) with
        {
            Directory = repository.Path,
            BaseCommit = basis,
            Branch = "run/35-land-0badcafe",
        };

        var words = new PullRequestWords(
            repository.Commits,
            NullLogger<PullRequestWords>.Instance,
            null,
            new LockedFilesGuard(repository.Git));

        var held = await words.BodyAsync(run, DiffSize.Nothing);

        held.ShouldContain("## Locked files waiting for the person", Case.Sensitive);
        held.ShouldContain("`CLAUDE.md`", Case.Sensitive);

        var allowed = run
            .Succeeded(1, "Allowed the change.")
            .WithStep(1, step => step with
            {
                Origin = RunStepOrigin.LockedFiles,
                Decision = DecideAnswer.ContinueWithFeedback,
                Commit = answer,
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "2.1",
                        Kind = PauseConcernKind.LockedFiles,
                        Sentence = "`CLAUDE.md` differs from the version you last allowed.",
                        File = "CLAUDE.md",
                        Answer = DecideAnswer.Allow,
                    },
                ],
            });

        var afterAllow = await words.BodyAsync(allowed, DiffSize.Nothing);

        afterAllow.ShouldNotContain("## Locked files waiting for the person", Case.Sensitive);
    }

    /// <summary>
    /// A run with no working copy behind it, carrying exactly these steps, for the reviewer
    /// section's own rules rather than for a repository.
    /// </summary>
    private static Run BareRun(params RunStepKind[] kinds) =>
        RunBuilder.WithSteps(kinds.Select(StepBuilder.Of).ToArray())
            .Identified("0badcafe")
            .ForCard(35, "Land a finished run as a pull request")
            .Build();
}
