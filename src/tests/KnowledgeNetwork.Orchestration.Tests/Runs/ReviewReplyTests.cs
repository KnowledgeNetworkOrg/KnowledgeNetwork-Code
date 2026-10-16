using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>
/// Reading a review's verdict out of its reply: the one reader the judgement, the step's sentence
/// and the pull request's reviewer section all share.
/// </summary>
public sealed class ReviewReplyTests
{
    [Fact]
    public void VerdictOf_VerdictAloneOnTheFirstLine_ReadsIt()
    {
        // The verdict where the prompt asks for it, in any case.
        Assert.Equal(ReviewVerdict.Pass, ReviewReply.VerdictOf("PASS"));
        Assert.Equal(ReviewVerdict.Minor, ReviewReply.VerdictOf("MINOR"));
        Assert.Equal(ReviewVerdict.Revise, ReviewReply.VerdictOf("REVISE"));
        Assert.Equal(ReviewVerdict.Revise, ReviewReply.VerdictOf("revise"));
    }

    [Fact]
    public void VerdictOf_FirstLineStartsWithTheVerdict_ReadsIt()
    {
        // The first line keeps its old rule: it may start with the verdict and go on.
        Assert.Equal(ReviewVerdict.Revise, ReviewReply.VerdictOf("REVISE — two gaps"));
    }

    [Fact]
    public void VerdictOf_VerdictInMarksOnTheFirstLine_ReadsIt()
    {
        // The first line accepts whatever a later line does, or a bare **MINOR** reply would fail.
        Assert.Equal(ReviewVerdict.Minor, ReviewReply.VerdictOf("**MINOR**\n\nMust fix: none."));
        Assert.Equal(ReviewVerdict.Pass, ReviewReply.VerdictOf("_PASS_"));
        Assert.Equal(ReviewVerdict.Pass, ReviewReply.VerdictOf("`PASS`"));
        Assert.Equal(ReviewVerdict.Revise, ReviewReply.VerdictOf("## REVISE\n\nMust fix:\n1. A gap."));
    }

    [Fact]
    public void VerdictOf_PreambleThenVerdictOnItsOwnLine_ReadsIt()
    {
        // The incident of 2026-10-01: a sound MINOR review whose reply opens with a sentence.
        var reply = "I've finished the checks. Nothing edits the shared empty notebook in place, "
            + "so that's safe and doesn't need a finding. Here is the review.\n\nMINOR\n\nMust fix: none.";

        Assert.Equal(ReviewVerdict.Minor, ReviewReply.VerdictOf(reply));
    }

    [Fact]
    public void VerdictOf_VerdictInBoldOnItsOwnLine_ReadsIt()
    {
        // Reviewers bold the verdict they were asked for; the marks are not part of it.
        Assert.Equal(
            ReviewVerdict.Pass,
            ReviewReply.VerdictOf("Here is my review.\n\n**PASS**\n\nMust fix: none."));
    }

    [Fact]
    public void VerdictOf_VerdictInOtherMarksAfterAPreamble_ReadsIt()
    {
        // Italic, code and heading marks are decoration as much as bold is, and case does not matter.
        Assert.Equal(ReviewVerdict.Pass, ReviewReply.VerdictOf("Here is my review.\n\n_PASS_"));
        Assert.Equal(ReviewVerdict.Pass, ReviewReply.VerdictOf("Here is my review.\n\n`PASS`"));
        Assert.Equal(ReviewVerdict.Pass, ReviewReply.VerdictOf("Here is my review.\n\n# PASS"));
        Assert.Equal(ReviewVerdict.Minor, ReviewReply.VerdictOf("Here is my review.\n\nminor"));
    }

    [Fact]
    public void VerdictOf_VerdictQuotedInProse_ReadsNone()
    {
        // A verdict mentioned in a sentence is not a verdict the step was promised, and reading one
        // would let a discussion of REVISE stop the run as though the reviewer had asked for it.
        Assert.Null(ReviewReply.VerdictOf("I would not call this a REVISE; it is close.\n\nMust fix: none."));
    }

    [Fact]
    public void VerdictOf_LaterLineStartsWithAVerdictAndGoesOn_ReadsNone()
    {
        // Only the first line may go on after its verdict; a later one doing so is a sentence.
        Assert.Null(ReviewReply.VerdictOf(
            "Here is the review.\n\nMinor nit in the docs, otherwise fine.\n\nMust fix: none."));
    }

    [Fact]
    public void VerdictOf_VerdictOnlyAfterTheFindingsHeading_ReadsNone()
    {
        // A verdict below the findings is not the one the step was promised.
        Assert.Null(ReviewReply.VerdictOf("Here is the review.\n\nMust fix: none.\n\nPASS"));
    }

    [Fact]
    public void VerdictOf_VerdictAfterABareFindingsHeading_ReadsNone()
    {
        // The search stops at a findings heading however it is written, not only at "Must fix:".
        Assert.Null(ReviewReply.VerdictOf("Here is the review.\n\n## Must fix\n\nPASS"));
        Assert.Null(ReviewReply.VerdictOf("Here is the review.\n\nOptional:\n\nPASS"));
    }

    [Fact]
    public void VerdictOf_FirstLineIsAFindingsHeading_ReadsNone()
    {
        // A reply that opens with its findings has already passed the place a verdict goes.
        Assert.Null(ReviewReply.VerdictOf("Must fix: none.\n\nMINOR"));
    }

    [Fact]
    public void VerdictOf_VerdictInsideACodeBlock_ReadsTheOneOutsideIt()
    {
        // A test run's PASS quoted before the verdict must not pass a review that asked for changes.
        Assert.Equal(
            ReviewVerdict.Revise,
            ReviewReply.VerdictOf("I reran the suite:\n```\nPASS\n```\n\nREVISE\n\nMust fix:\n1. A gap."));
        Assert.Null(ReviewReply.VerdictOf("I reran the suite:\n```\nPASS\n```\n\nMust fix: none."));
    }

    [Fact]
    public void VerdictOf_NoVerdict_ReadsNone()
    {
        // A reply with no verdict must fail the step, not pass it.
        Assert.Null(ReviewReply.VerdictOf("I had a look around and it seems fine."));
        Assert.Null(ReviewReply.VerdictOf(""));
    }

    [Fact]
    public void VerdictLineOf_PreambleThenVerdict_ReturnsTheVerdictsLine()
    {
        // The pull request bolds this line and keeps the ones before it, so it must be the verdict's.
        IReadOnlyList<string> lines = ["Here is the review.", "", "MINOR", "", "Must fix: none."];

        Assert.Equal(2, ReviewReply.VerdictLineOf(lines));
    }
}
