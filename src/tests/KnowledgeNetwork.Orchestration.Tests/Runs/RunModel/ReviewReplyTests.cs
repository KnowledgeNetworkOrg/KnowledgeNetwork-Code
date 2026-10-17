using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.RunModel;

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
        ReviewReply.VerdictOf("PASS").ShouldBe(ReviewVerdict.Pass);
        ReviewReply.VerdictOf("MINOR").ShouldBe(ReviewVerdict.Minor);
        ReviewReply.VerdictOf("REVISE").ShouldBe(ReviewVerdict.Revise);
        ReviewReply.VerdictOf("revise").ShouldBe(ReviewVerdict.Revise);
    }

    [Fact]
    public void VerdictOf_FirstLineStartsWithTheVerdict_ReadsIt()
    {
        // The first line keeps its old rule: it may start with the verdict and go on.
        ReviewReply.VerdictOf("REVISE — two gaps").ShouldBe(ReviewVerdict.Revise);
    }

    [Fact]
    public void VerdictOf_VerdictInMarksOnTheFirstLine_ReadsIt()
    {
        // The first line accepts whatever a later line does, or a bare **MINOR** reply would fail.
        ReviewReply.VerdictOf("**MINOR**\n\nMust fix: none.").ShouldBe(ReviewVerdict.Minor);
        ReviewReply.VerdictOf("_PASS_").ShouldBe(ReviewVerdict.Pass);
        ReviewReply.VerdictOf("`PASS`").ShouldBe(ReviewVerdict.Pass);
        ReviewReply.VerdictOf("## REVISE\n\nMust fix:\n1. A gap.").ShouldBe(ReviewVerdict.Revise);
    }

    [Fact]
    public void VerdictOf_PreambleThenVerdictOnItsOwnLine_ReadsIt()
    {
        // The incident of 2026-10-01: a sound MINOR review whose reply opens with a sentence.
        var reply = "I've finished the checks. Nothing edits the shared empty notebook in place, "
            + "so that's safe and doesn't need a finding. Here is the review.\n\nMINOR\n\nMust fix: none.";

        ReviewReply.VerdictOf(reply).ShouldBe(ReviewVerdict.Minor);
    }

    [Fact]
    public void VerdictOf_VerdictInBoldOnItsOwnLine_ReadsIt()
    {
        // Reviewers bold the verdict they were asked for; the marks are not part of it.
        ReviewReply.VerdictOf("Here is my review.\n\n**PASS**\n\nMust fix: none.").ShouldBe(ReviewVerdict.Pass);
    }

    [Fact]
    public void VerdictOf_VerdictInOtherMarksAfterAPreamble_ReadsIt()
    {
        // Italic, code and heading marks are decoration as much as bold is, and case does not matter.
        ReviewReply.VerdictOf("Here is my review.\n\n_PASS_").ShouldBe(ReviewVerdict.Pass);
        ReviewReply.VerdictOf("Here is my review.\n\n`PASS`").ShouldBe(ReviewVerdict.Pass);
        ReviewReply.VerdictOf("Here is my review.\n\n# PASS").ShouldBe(ReviewVerdict.Pass);
        ReviewReply.VerdictOf("Here is my review.\n\nminor").ShouldBe(ReviewVerdict.Minor);
    }

    [Fact]
    public void VerdictOf_VerdictQuotedInProse_ReadsNone()
    {
        // A verdict mentioned in a sentence is not a verdict the step was promised, and reading one
        // would let a discussion of REVISE stop the run as though the reviewer had asked for it.
        ReviewReply.VerdictOf("I would not call this a REVISE; it is close.\n\nMust fix: none.").ShouldBeNull();
    }

    [Fact]
    public void VerdictOf_LaterLineStartsWithAVerdictAndGoesOn_ReadsNone()
    {
        // Only the first line may go on after its verdict; a later one doing so is a sentence.
        ReviewReply.VerdictOf(
            "Here is the review.\n\nMinor nit in the docs, otherwise fine.\n\nMust fix: none.").ShouldBeNull();
    }

    [Fact]
    public void VerdictOf_VerdictOnlyAfterTheFindingsHeading_ReadsNone()
    {
        // A verdict below the findings is not the one the step was promised.
        ReviewReply.VerdictOf("Here is the review.\n\nMust fix: none.\n\nPASS").ShouldBeNull();
    }

    [Fact]
    public void VerdictOf_VerdictAfterABareFindingsHeading_ReadsNone()
    {
        // The search stops at a findings heading however it is written, not only at "Must fix:".
        ReviewReply.VerdictOf("Here is the review.\n\n## Must fix\n\nPASS").ShouldBeNull();
        ReviewReply.VerdictOf("Here is the review.\n\nOptional:\n\nPASS").ShouldBeNull();
    }

    [Fact]
    public void VerdictOf_FirstLineIsAFindingsHeading_ReadsNone()
    {
        // A reply that opens with its findings has already passed the place a verdict goes.
        ReviewReply.VerdictOf("Must fix: none.\n\nMINOR").ShouldBeNull();
    }

    [Fact]
    public void VerdictOf_VerdictInsideACodeBlock_ReadsTheOneOutsideIt()
    {
        // A test run's PASS quoted before the verdict must not pass a review that asked for changes.
        ReviewReply.VerdictOf("I reran the suite:\n```\nPASS\n```\n\nREVISE\n\nMust fix:\n1. A gap.").ShouldBe(ReviewVerdict.Revise);
        ReviewReply.VerdictOf("I reran the suite:\n```\nPASS\n```\n\nMust fix: none.").ShouldBeNull();
    }

    [Fact]
    public void VerdictOf_NoVerdict_ReadsNone()
    {
        // A reply with no verdict must fail the step, not pass it.
        ReviewReply.VerdictOf("I had a look around and it seems fine.").ShouldBeNull();
        ReviewReply.VerdictOf("").ShouldBeNull();
    }

    [Fact]
    public void VerdictLineOf_PreambleThenVerdict_ReturnsTheVerdictsLine()
    {
        // The pull request bolds this line and keeps the ones before it, so it must be the verdict's.
        IReadOnlyList<string> lines = ["Here is the review.", "", "MINOR", "", "Must fix: none."];

        ReviewReply.VerdictLineOf(lines).ShouldBe(2);
    }
}
