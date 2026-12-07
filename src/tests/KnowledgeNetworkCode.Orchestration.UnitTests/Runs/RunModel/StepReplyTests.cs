using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel;

/// <summary>
/// Reading a step's reply into the sections a review's findings, the loop's progress check and the
/// pull request's body all share.
/// </summary>
public sealed class StepReplyTests
{
    [Theory]
    [InlineData("Nit")]
    [InlineData("Nit:")]
    [InlineData("**Nit:**")]
    [InlineData("## Nit")]
    [InlineData("Nits")]
    [InlineData("**Nits:**")]
    public void SectionOf_EachNitHeading_ReadsTheNitSection(string line) =>
        StepReply.SectionOf(line).ShouldBe(StepReply.Section.Nit);

    [Fact]
    public void SectionOf_NitpickingTheName_ReadsNoSection() =>
        StepReply.SectionOf("Nitpicking the name").ShouldBe(StepReply.Section.None);

    [Fact]
    public void MustFixFindingsOf_NitHeading_StopsThere()
    {
        var findings = StepReply.MustFixFindingsOf(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.\n\n## Nit\n1. A wording nit.");

        findings.ShouldHaveSingleItem().ShouldBe("1. src/Reader.cs:2 does not buffer.");
    }

    [Fact]
    public void MustFixFindingsOf_OptionalThenNitHeading_StopsThere()
    {
        var findings = StepReply.MustFixFindingsOf(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.\n\nOptional:\n1. A finding."
            + "\n\nNit:\n1. A wording nit.");

        findings.ShouldHaveSingleItem().ShouldBe("1. src/Reader.cs:2 does not buffer.");
    }

    [Fact]
    public void MustFixFindingsOf_NitThenOptionalHeading_StopsAtTheNit()
    {
        // With the Nit heading first, only the Nit heading can end the Must fix list in time.
        var findings = StepReply.MustFixFindingsOf(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.\n\nNits:\n1. A wording nit."
            + "\n\nOptional:\n1. A finding.");

        findings.ShouldHaveSingleItem().ShouldBe("1. src/Reader.cs:2 does not buffer.");
    }

    [Theory]
    [InlineData("Must fix: none\n\nNit:\nnone\n\nAssumptions: none")]
    [InlineData("Must fix: none\n\nNit: none.")]
    [InlineData("Must fix: none\n\n**Nit:**\n\nFLAG: scope: a question")]
    [InlineData("Must fix:\n1. src/Reader.cs:2 does not buffer.")]
    [InlineData("Must fix: none\n\nNit:\n1. None.")]
    [InlineData("Must fix: none\n\nNit:\nNo nits.")]
    [InlineData("Must fix: none\n\nNit: N/A")]
    public void HasNitFindings_NoneOrNoHeading_IsFalse(string reply) =>
        StepReply.HasNitFindings(reply).ShouldBeFalse();

    [Theory]
    [InlineData("Must fix: none\n\nNit:\n1. src/Reader.cs:2 rename the field.")]
    [InlineData("Must fix: none\n\nNit: src/Reader.cs:2 rename the field.")]
    [InlineData("Must fix: none\n\n## Nits\n- src/Reader.cs:2 rename the field.\n\nAssumptions: none")]
    public void HasNitFindings_AFindingUnderTheHeading_IsTrue(string reply) =>
        StepReply.HasNitFindings(reply).ShouldBeTrue();

    [Fact]
    public void MustFixFindingsOf_HeadingWithoutColon_ReadsFindings()
    {
        // A reply may bold or head its Must fix list without the colon, and the findings below it
        // are still findings.
        var findings = StepReply.MustFixFindingsOf(
            "REVISE\n\n**Must fix**\n1. src/Reader.cs:2 does not buffer.");

        findings.ShouldHaveSingleItem().ShouldBe("1. src/Reader.cs:2 does not buffer.");
    }

    [Fact]
    public void MustFixFindingsOf_OptionalHeadingWithoutColon_StopsThere()
    {
        // The Optional heading ends the Must fix list whether or not it carries its colon, so a
        // finding below it is not read as a Must fix one.
        var findings = StepReply.MustFixFindingsOf(
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.\n\n## Optional\n1. A nit.");

        findings.ShouldHaveSingleItem().ShouldBe("1. src/Reader.cs:2 does not buffer.");
    }

    [Fact]
    public void MustFixFindingsOf_FindingStartsWithMustFix_IsAFinding()
    {
        // A sentence that merely begins with the heading words is not the heading itself, so a
        // finding that opens "Must fix the null check" is read as a finding.
        var findings = StepReply.MustFixFindingsOf(
            "REVISE\n\nMust fix:\nMust fix the null check in src/Reader.cs:2.");

        findings.ShouldHaveSingleItem().ShouldBe("Must fix the null check in src/Reader.cs:2.");
    }

    [Fact]
    public void ScopeNoticesIn_ReplyWithTheHeading_CollectsTheContent()
    {
        // A step that wrote a non-blocking scope observation under its own heading has it carried
        // to the pull request, in the step's own words.
        var notices = StepReply.ScopeNoticesIn(
        [
            "PASS\n\nMust fix: none.\n\nNoticed outside this card's scope:\n"
            + "1. src/Config.cs also reads the old key.\n\nAssumptions: none",
        ]);

        notices.ShouldHaveSingleItem().ShouldContain("src/Config.cs also reads the old key.", Case.Sensitive);
    }

    [Fact]
    public void ScopeNoticesIn_NoHeading_ReturnsNothing()
    {
        StepReply.ScopeNoticesIn(["PASS\n\nMust fix: none."]).ShouldBeEmpty();
    }

    [Fact]
    public void ScopeNoticesIn_HeadingWithNoneUnderIt_ReturnsNothing()
    {
        // "None" is a step saying it noticed nothing, and carrying it would put an empty observation
        // on the pull request.
        StepReply.ScopeNoticesIn(
        [
            "PASS\n\nMust fix: none.\n\nNoticed outside this card's scope:\nnone",
        ]).ShouldBeEmpty();
    }

    [Fact]
    public void ScopeNoticesIn_TheSameNoteInTwoRounds_IsListedOnce()
    {
        // A note still open in a later round is the same note, not a second one: listing it once per
        // round would repeat it on the pull request for every round the loop took.
        var notices = StepReply.ScopeNoticesIn(
        [
            "PASS\n\nNoticed outside this card's scope:\n1. src/Config.cs also reads the old key.",
            "PASS\n\nNoticed outside this card's scope:\n1. src/Config.cs also reads the old key.",
        ]);

        notices.ShouldHaveSingleItem().ShouldBe("1. src/Config.cs also reads the old key.");
    }

    [Fact]
    public void ScopeNoticesIn_AFlagAfterTheNote_EndsTheNotice()
    {
        // The FLAG line closes a reply, so a note before it must not swallow the question after it.
        var notices = StepReply.ScopeNoticesIn(
        [
            "REVISE\n\nNoticed outside this card's scope:\n1. src/Config.cs also reads the old key.\n\n"
            + "FLAG: scope: Does this change also touch the caller?",
        ]);

        notices.ShouldHaveSingleItem().ShouldBe("1. src/Config.cs also reads the old key.");
    }

    [Fact]
    public void ScopeNoticesIn_AHeadingWithTheNoteOnItsOwnLine_KeepsIt()
    {
        // A step may write its note on the heading's own line rather than below it, and dropping it
        // would lose the observation altogether.
        var notices = StepReply.ScopeNoticesIn(
        [
            "PASS\n\nNoticed outside this card's scope: src/Config.cs also reads the old key.",
        ]);

        notices.ShouldHaveSingleItem().ShouldBe("src/Config.cs also reads the old key.");
    }

    [Fact]
    public void ScopeNoticesIn_LineStartsOptionally_KeepsReading()
    {
        // "Optionally, ..." begins a sentence rather than the Optional heading, so it does not end
        // the notice and is kept as part of the observation.
        var notices = StepReply.ScopeNoticesIn(
        [
            "PASS\n\nNoticed outside this card's scope:\n"
            + "Optionally, src/Config.cs also reads the old key.",
        ]);

        notices.ShouldHaveSingleItem().ShouldBe("Optionally, src/Config.cs also reads the old key.");
    }
}
