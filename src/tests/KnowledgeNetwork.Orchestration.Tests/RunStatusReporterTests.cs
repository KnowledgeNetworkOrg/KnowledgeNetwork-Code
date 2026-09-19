using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Runs;
using KnowledgeNetwork.Orchestration.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// Deciding whether a moment in a run should move somebody's card, and to where.
/// </summary>
/// <remarks>
/// Two rules carry everything here. <b>Unmapped means write nothing</b>, so a tool nobody has
/// configured never touches a board it was merely pointed at. And <b>a board that will not take a
/// write must never fail a run</b>: GitHub owns what needs doing, this tool owns the running of it,
/// and a run brought down by a label is the coupling the whole design exists to avoid.
/// </remarks>
public sealed class RunStatusReporterTests
{
    [Fact]
    public async Task ReportAsync_NothingMapped_MovesNothing()
    {
        var writer = new PretendBoardWriter();

        // The shipped default: every moment unmapped. A freshly installed tool pointed at a real
        // board must be able to run without rearranging it.
        await Report(writer, new StatusMappingOptions(), RunMoment.Started);
        await Report(writer, new StatusMappingOptions(), RunMoment.PullRequestOpened);
        await Report(writer, new StatusMappingOptions(), RunMoment.Failed);

        Assert.Empty(writer.Moves);
    }

    [Fact]
    public async Task ReportAsync_MomentMapped_MovesToNamedColumn()
    {
        var writer = new PretendBoardWriter();

        var mapping = new StatusMappingOptions
        {
            RunStarted = "In progress",
            PullRequestOpened = "In review",
        };

        await Report(writer, mapping, RunMoment.Started);
        await Report(writer, mapping, RunMoment.PullRequestOpened);

        // The column names are the user's, never this code's. "In review" is a column on the board
        // this tool was built against and on nobody else's necessarily.
        Assert.Equal([("PVTI_card", "In progress"), ("PVTI_card", "In review")], writer.Moves);
    }

    [Fact]
    public async Task ReportAsync_FailedNotMapped_MovesNothing()
    {
        var writer = new PretendBoardWriter();
        var mapping = new StatusMappingOptions { RunStarted = "In progress" };

        await Report(writer, mapping, RunMoment.Failed);

        // Moving somebody's card backwards because a machine had a bad minute is worse than leaving
        // it alone, so this moment is unmapped even when the others are set.
        Assert.Empty(writer.Moves);
    }

    [Fact]
    public async Task ReportAsync_NoCardItem_MovesNothing()
    {
        var writer = new PretendBoardWriter();

        await Report(
            writer,
            new StatusMappingOptions { RunStarted = "In progress" },
            RunMoment.Started,
            itemId: null);

        Assert.Empty(writer.Moves);
    }

    [Fact]
    public async Task ReportAsync_BoardRefuses_DoesNotThrow()
    {
        var writer = new PretendBoardWriter(refuse: "GitHub said no.");

        // The work is done, committed and pushed regardless; only the label is missing, and a
        // person can drag that. Throwing here would turn a cosmetic failure into a lost run.
        await Report(writer, new StatusMappingOptions { RunStarted = "In progress" }, RunMoment.Started);

        Assert.Single(writer.Moves);
    }

    private static Task Report(
        IBoardStatusWriter writer,
        StatusMappingOptions mapping,
        RunMoment moment,
        string? itemId = "PVTI_card")
    {
        var reporter = new RunStatusReporter(
            writer,
            new FixedOptions<StatusMappingOptions>(mapping),
            NullLogger<RunStatusReporter>.Instance);

        return reporter.ReportAsync(
            new Run
            {
                Id = "0badcafe",
                Repository = "someone/some-repo",
                CardNumber = 36,
                CardTitle = "Write the card's status back as a run progresses",
                ItemId = itemId,
                StartedAt = DateTimeOffset.UtcNow,
                Steps = Workflow.Default.NewSteps(),
            },
            moment);
    }
}
