using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.BranchRecord;

/// <summary>
/// The one place a step's ending is written: the subject it builds, what it stages, the trailers it
/// carries and what it does when git refuses.
/// </summary>
public sealed class StepSealTests
{
    [Theory]
    [InlineData(31, "The title", "#31 — The title")]
    [InlineData(null, "The title", "card — The title")]
    [InlineData(31, "", "#31")]
    [InlineData(null, "", "card")]
    public void CardWords_Always_NamesTheCard(int? number, string title, string expected)
    {
        var run = Run() with { CardNumber = number, CardTitle = title };

        StepSeal.CardWords(run).ShouldBe(expected);
    }

    [Theory]
    [InlineData("", "Change #31 — The title")]
    [InlineData(" — attempt 2", "Change #31 — The title — attempt 2")]
    public async Task CommitAsync_Always_WritesTheVerbTheCardWordsAndTheEndingAsTheSubject(
        string ending,
        string expected)
    {
        var commits = new KeepingCommits();
        var run = Run();

        await Seal(commits).CommitAsync(Request(run) with { Ending = ending }, CancellationToken.None);

        commits.Written!.Subject.ShouldBe(expected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CommitAsync_Always_StagesTheRecordThenTheWordsFileThenTheRest(bool withRecord)
    {
        var commits = new KeepingCommits();
        var run = Run();

        await Seal(commits).CommitAsync(
            Request(run, withRecord) with { WordsFile = "words.md", AlsoStage = ["stray.cs"] },
            CancellationToken.None);

        var expected = new List<string>();

        if (withRecord)
        {
            expected.Add(RunRecordFile.RelativePathOf(run));
        }

        expected.Add("words.md");
        expected.Add("stray.cs");

        commits.Written!.AlsoStage.ShouldBe(expected);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(null)]
    public async Task CommitAsync_Always_WritesTheStepsTrailersInOrder(int? attempt)
    {
        var commits = new KeepingCommits();
        var run = Run();

        await Seal(commits).CommitAsync(
            Request(run, attempt: attempt) with { Held = ["CLAUDE.md"] },
            CancellationToken.None);

        var trailers = commits.Written!.Trailers;

        trailers[0].Key.ShouldBe("Run-Id");
        trailers[^1].Key.ShouldBe("Outcome");

        var heldAt = trailers.ToList().FindIndex(trailer => trailer.Key == "Held");

        heldAt.ShouldBeGreaterThanOrEqualTo(0);
        heldAt.ShouldBeLessThan(trailers.Count - 1);

        if (attempt is { } number)
        {
            trailers.ShouldContain(new KeyValuePair<string, string>("Attempt", number.ToString()));
            trailers.ShouldContain(new KeyValuePair<string, string>("Cause", StepTrailers.CauseOf(number)));
        }
        else
        {
            trailers.ShouldNotContain(trailer => trailer.Key == "Attempt");
            trailers.ShouldNotContain(trailer => trailer.Key == "Cause");
        }
    }

    [Fact]
    public async Task CommitAsync_GitRefuses_LogsAndGivesNull()
    {
        var logger = new RecordingLogger<StepSeal>();
        var seal = new StepSeal(new KeepingCommits(refuses: true), Record, logger);

        var commit = await seal.CommitAsync(Request(Run()), CancellationToken.None);

        commit.ShouldBeNull();

        logger.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Warning
            && entry.Message.Contains("could not commit its", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CommitOrThrowAsync_GitRefuses_LetsItThrough()
    {
        var seal = new StepSeal(new KeepingCommits(refuses: true), Record, NullLogger<StepSeal>.Instance);

        await Should.ThrowAsync<GitCommandException>(
            () => seal.CommitOrThrowAsync(Request(Run()), CancellationToken.None));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PushAsync_Always_PushesOnlyARunWithABranch(bool hasBranch)
    {
        var commits = new PretendCommits();
        var run = Run() with { Branch = hasBranch ? "run/31-the-title" : null };

        await Seal(commits).PushAsync(run, "somewhere", CancellationToken.None);

        if (hasBranch)
        {
            commits.Pushed.ShouldBe(["run/31-the-title"]);
        }
        else
        {
            commits.Pushed.ShouldBeEmpty();
        }
    }

    private static readonly IRunRecordFile Record = new RunRecordFile(NullLogger<RunRecordFile>.Instance);

    private static StepSeal Seal(IStepCommits commits) => new(commits, Record, NullLogger<StepSeal>.Instance);

    private static Run Run() => RunBuilder.Usual().ForCard(31, "The title").Build();

    private static StepSealRequest Request(Run run, bool withRecord = true, int? attempt = 1) => new()
    {
        Run = run,
        Step = run.Steps[1],
        Position = 1,
        StepBase = "basec0ffee",
        Directory = "somewhere",
        Verb = "Change",
        Outcome = StepOutcome.Failed,
        WithRecord = withRecord,
        Agent = "claude-code 2.1.269",
        Session = "session-42",
        Attempt = attempt,
    };

    /// <summary>Keeps the request it is given, or refuses the write the way git does.</summary>
    private sealed class KeepingCommits(bool refuses = false) : DelegatingStepCommits(new PretendCommits())
    {
        public StepCommitRequest? Written { get; private set; }

        public override Task<string> WriteAsync(
            StepCommitRequest request, CancellationToken cancellationToken = default)
        {
            if (refuses)
            {
                throw new GitCommandException("git could not commit.");
            }

            Written = request;

            return Task.FromResult("sealed");
        }
    }
}
