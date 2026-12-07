using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.TestSupport.Builders;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

public sealed class DiscardedRunNoteTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.Parse("2026-10-30T10:00:00Z");

    [Fact]
    public void Words_AFailedRunWithAPullRequest_NamesItAndWhereItsCommitsAreKept()
    {
        var note = DiscardedRunNote.Words(FailedAtEdit(pullRequest: 50), At);

        note.ShouldBe(
            "**Discarded:** run `a3f21b9c` of this card was discarded on 2026-10-30."
            + " It had failed at Edit, which said `The edit step failed: the token was gone.`"
            + " Its pull request, #50, was closed; GitHub keeps its commits at `pull/50/head`, so the"
            + " steps and the reviews can still be read there."
            + "\n<!-- kn-code-discarded-run:a3f21b9c -->");
    }

    // The time's own offset gives another day than UTC does in both rows.
    [Theory]
    [InlineData("2026-10-30T23:30:00-05:00", "2026-10-31")]
    [InlineData("2026-10-31T01:30:00+05:00", "2026-10-30")]
    public void Words_ADiscardLateInTheEveningElsewhere_NamesTheUtcDate(string at, string utcDate)
    {
        var note = DiscardedRunNote.Words(FailedAtEdit(), DateTimeOffset.Parse(at));

        note.ShouldContain($"was discarded on {utcDate}.", Case.Sensitive);
    }

    [Fact]
    public void Words_ARunThatNeverOpenedAPullRequest_SaysThisLineIsWhatIsLeft()
    {
        var note = DiscardedRunNote.Words(FailedAtEdit(), At);

        note.ShouldContain(
            "It never opened a pull request. Its working copy and its record are gone, and this line is"
            + " what is left of it.",
            Case.Sensitive);
        note.ShouldNotContain("pull request, #", Case.Sensitive);
    }

    [Theory]
    [InlineData(
        "finished",
        "It had finished; its last step, Land, said `Pushed the branch and opened pull request #50.`")]
    [InlineData("failed", "It had failed at Edit, which said `The edit step failed: the token was gone.`")]
    [InlineData("failed without a sentence", "It had failed at Edit.")]
    [InlineData("cancelled", "It had been cancelled at Edit, which said `A person cancelled it.`")]
    [InlineData("interrupted", "It had been interrupted at Edit, which said `The tool stopped.`")]
    [InlineData("a round", "It had failed at Review (round 2), which said `It said no.`")]
    public void Words_EachEnding_SaysHowTheRunEnded(string ending, string expected) =>
        DiscardedRunNote.Words(Ended(ending), At).ShouldContain(expected, Case.Sensitive);

    [Fact]
    public void Words_TheStepsSentence_IsOneLineWithItsBackticksTurnedIntoApostrophes()
    {
        var note = DiscardedRunNote.Words(
            FailedAtEdit("It touched `src/a.cs`.\nAnd left it there."), At);

        note.ShouldContain(
            "which said `It touched 'src/a.cs'. And left it there.`", Case.Sensitive);
    }

    [Fact]
    public void Words_ASentenceOver300Characters_IsCutWithAnEllipsis()
    {
        var note = DiscardedRunNote.Words(FailedAtEdit(new string('x', 400)), At);

        note.ShouldContain("which said `" + new string('x', 300) + "…`", Case.Sensitive);
        note.ShouldNotContain(new string('x', 301), Case.Sensitive);
    }

    [Fact]
    public void Words_ASentenceWithoutAFullStop_GetsOneOutsideItsCodeSpan()
    {
        var note = DiscardedRunNote.Words(FailedAtEdit("The token was gone", pullRequest: 50), At);

        note.ShouldContain("which said `The token was gone`. Its pull request", Case.Sensitive);
    }

    private static Run Ended(string ending) => ending switch
    {
        "finished" => Finished(),
        "failed" => FailedAtEdit(),
        "failed without a sentence" => FailedAtEdit(""),
        "cancelled" => BeforeEdit().WithStep(2, step => step with
        {
            State = RunStepState.Cancelled,
            Detail = "A person cancelled it.",
        }),
        "interrupted" => BeforeEdit().Interrupted(2, "The tool stopped."),
        "a round" => BeforeEdit()
            .Succeeded(2, "Made the change.")
            .WithStep(3, step => step with
            {
                State = RunStepState.Failed,
                Detail = "It said no.",
                Round = 2,
            }),
        _ => throw new ArgumentOutOfRangeException(nameof(ending)),
    };

    private static Run Finished() =>
        RunBuilder.Usual().Build()
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Succeeded(2, "Made the change.")
            .Succeeded(3, "Reviewed the change: PASS.")
            .Succeeded(4, "The checks passed.")
            .Succeeded(5, "Pushed the branch and opened pull request #50.");

    private static Run BeforeEdit() =>
        RunBuilder.Usual().Build()
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.");

    private static Run FailedAtEdit(string? detail = "The edit step failed: the token was gone.", int? pullRequest = null)
    {
        var builder = pullRequest is { } number ? RunBuilder.Usual().OpeningPullRequest(number) : RunBuilder.Usual();

        return builder.Build()
            .Succeeded(0, "Copied the repository and cut a branch.")
            .Succeeded(1, "Wrote a plan.")
            .Failed(2, detail ?? "");
    }
}
