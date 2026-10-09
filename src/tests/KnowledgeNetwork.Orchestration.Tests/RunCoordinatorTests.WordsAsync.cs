using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Power;
using KnowledgeNetwork.Orchestration.Processes;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Tests;

public sealed partial class RunCoordinatorTests
{
    /// <summary>
    /// The page's material for a gate: every step that has words, in order, each read out of the
    /// commit that sealed its file rather than out of the working copy.
    /// </summary>
    [Fact]
    public async Task WordsAsync_StepsWithFiles_ReturnsEachStepsWordsInOrder()
    {
        using var folder = new TempFolder();

        await WithFreshStore(async store =>
        {
            var run = (NewStoredRun() with { Directory = folder.Path })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Recording(1, "c1", null)
                .Succeeded(2, "Made the change.")
                .Recording(2, "c2", null);

            StoredRuns.AddWithMoves(store, run);

            var commits = new WordsCommits((commit, _) => commit switch
            {
                "c1" => "The plan's words.",
                "c2" => "The change's words.",
                _ => "",
            });

            using var coordinator = NewCoordinator(store, commits: commits);

            var words = await coordinator.WordsAsync(run.Id);

            Assert.NotNull(words);
            Assert.Equal(2, words.Count);

            // Position and name travel with the text, because the name alone identifies nothing.
            Assert.Equal((1, "Plan", "The plan's words."), (words[0].Position, words[0].Name, words[0].Words));
            Assert.Equal((2, "Edit", "The change's words."), (words[1].Position, words[1].Name, words[1].Words));

            // Each step's own commit was asked for its own file, and the steps with no commit —
            // the ones not reached yet — were never asked at all.
            Assert.Equal(
                [
                    ("c1", StepFiles.PathOf(run, 1, run.Steps[1])),
                    ("c2", StepFiles.PathOf(run, 2, run.Steps[2])),
                ],
                commits.Asked);
        });
    }

    /// <summary>
    /// A step whose file is not in its commit has no words — a run stored before files existed, or
    /// one whose file could not be written — and the page must show nothing rather than an empty
    /// step to explain.
    /// </summary>
    [Fact]
    public async Task WordsAsync_CommitWithoutFile_SkipsTheStep()
    {
        using var folder = new TempFolder();

        await WithFreshStore(async store =>
        {
            var run = (NewStoredRun() with { Directory = folder.Path })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Recording(1, "c1", null);

            StoredRuns.AddWithMoves(store, run);

            var commits = new WordsCommits((_, _) => "");

            using var coordinator = NewCoordinator(store, commits: commits);

            var words = await coordinator.WordsAsync(run.Id);

            Assert.NotNull(words);
            Assert.Empty(words);

            // It was asked — the step has a commit — and answered with nothing.
            Assert.Single(commits.Asked);
        });
    }

    /// <summary>A run whose working copy never got made has no words, but is still a run to draw.</summary>
    [Fact]
    public async Task WordsAsync_RunWithoutWorkingCopy_ReturnsEmpty()
    {
        await WithFreshStore(async store =>
        {
            var run = NewStoredRun();
            store.Add(run);

            var commits = new WordsCommits((_, _) => "Words that must not be read.");

            using var coordinator = NewCoordinator(store, commits: commits);

            Assert.Empty(await coordinator.WordsAsync(run.Id) ?? []);
            Assert.Empty(commits.Asked);
        });
    }

    /// <summary>
    /// A run whose working copy is gone — deleted by hand, lost on a restart, or released by a
    /// Discard racing this read — has no words rather than a failure. Git cannot be asked anything
    /// in a folder that is not there, and a page watching a run being cleared away must not be
    /// shown a 500 instead.
    /// </summary>
    [NeedsGitFact]
    public async Task WordsAsync_WorkingCopyGone_ReturnsEmpty()
    {
        using var repository = await TempRepository.NewAsync();

        await WithFreshStore(async store =>
        {
            var run = (NewStoredRun() with { Directory = Path.Combine(repository.Path, "gone") })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Recording(1, "c1", null);

            StoredRuns.AddWithMoves(store, run);

            using var coordinator = NewCoordinator(store, commits: repository.Commits);

            Assert.Empty(await coordinator.WordsAsync(run.Id) ?? []);
        });
    }

    /// <summary>
    /// A read that fails on its own costs only the steps it can no longer reach: one git that took
    /// too long loses its own step while the steps around it still read, and a working copy
    /// released partway through by a Discard empties the steps after it. Either way the page
    /// watching a run being cleared away must not be shown a 500.
    /// </summary>
    [Fact]
    public async Task WordsAsync_OneReadFails_LosesOnlyItsStep()
    {
        using var folder = new TempFolder();

        await WithFreshStore(async store =>
        {
            var run = (NewStoredRun() with { Directory = folder.Path })
                .Succeeded(0, "Copied the repository and cut a branch.")
                .Succeeded(1, "Wrote a plan.")
                .Recording(1, "c1", null)
                .Succeeded(2, "Made the change.")
                .Recording(2, "c2", null)
                .Succeeded(3, "Reviewed the change.")
                .Recording(3, "c3", null);

            StoredRuns.AddWithMoves(store, run);

            // The real FileAsync turns a git that cannot start — the copy gone, or a read that
            // timed out — into a GitCommandException, so that is what the middle read throws.
            var commits = new WordsCommits((commit, _) => commit switch
            {
                "c1" => "The plan's words.",
                "c3" => "The review's words.",
                _ => throw new GitCommandException("The working copy is gone.", GitFailure.CouldNotRunGit),
            });

            using var coordinator = NewCoordinator(store, commits: commits);

            var words = await coordinator.WordsAsync(run.Id);

            Assert.NotNull(words);
            Assert.Equal(2, words.Count);
            Assert.Equal((1, "Plan", "The plan's words."), (words[0].Position, words[0].Name, words[0].Words));
            Assert.Equal((3, "Review", "The review's words."), (words[1].Position, words[1].Name, words[1].Words));
        });
    }

    [Fact]
    public async Task WordsAsync_NoSuchRun_ReturnsNull()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = NewCoordinator(store);

            Assert.Null(await coordinator.WordsAsync("nope"));
        });
    }
}
