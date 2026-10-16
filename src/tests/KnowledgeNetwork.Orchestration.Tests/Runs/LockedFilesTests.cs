using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>The repository's list of locked files and which changed files it holds (ADR-010, addendum of 2026-10-13).</summary>
public sealed class LockedFilesTests
{
    private const string List = """
        # Files a run's agent may not change without a person's Allow.
        [locked]
        CLAUDE.md
        docs/ADR-*.md
        docs/archive/
        .claude/**

        [named by the card]
        start.cmd
        src/**/LoopRules.cs
        """;

    [Theory]
    [InlineData("CLAUDE.md", FileTier.Locked)]
    [InlineData("docs/ADR-010-decisions-are-button-presses.md", FileTier.Locked)]
    [InlineData("docs/archive/MVP.md", FileTier.Locked)]
    [InlineData("docs/archive/deep/old.md", FileTier.Locked)]
    [InlineData(".claude/commands/kn-code-sync.md", FileTier.Locked)]
    [InlineData(".kncode/locked-files", FileTier.Locked)]
    [InlineData("start.cmd", FileTier.NamedByCard)]
    [InlineData("src/backend/Runs/LoopRules.cs", FileTier.NamedByCard)]
    [InlineData("docs/STEP_MOVES_SPEC.md", FileTier.Free)]
    [InlineData("docs/sub/ADR-001.md", FileTier.Free)]
    [InlineData("README.md", FileTier.Free)]
    [InlineData("src/CLAUDE.md", FileTier.Free)]
    public void TierOf_PathAgainstTheList_SaysItsTier(string path, FileTier tier)
    {
        Assert.Equal(tier, LockedFiles.Parse(List).TierOf(path));
    }

    [Fact]
    public void Parse_EmptyText_LocksOnlyTheListItself()
    {
        var locked = LockedFiles.Parse("");

        Assert.True(locked.IsEmpty);
        Assert.Equal(FileTier.Locked, locked.TierOf(LockedFiles.ListPath));
        Assert.Equal(FileTier.Free, locked.TierOf("CLAUDE.md"));
    }

    [Fact]
    public void Parse_LinesUnderAnUnknownHeading_LocksNothing()
    {
        Assert.True(LockedFiles.Parse("[sometimes]\nCLAUDE.md\n").IsEmpty);
    }

    [Fact]
    public void Held_LockedAndFreeChanged_HoldsOnlyTheLocked()
    {
        var held = LockedFiles.Parse(List).Held(["src/a.cs", "CLAUDE.md", "docs/ADR-004.md"], "Fix the reader");

        Assert.Equal(["CLAUDE.md", "docs/ADR-004.md"], held);
    }

    [Fact]
    public void Held_LockedFileTheCardNames_StillHoldsIt()
    {
        // Only a person's Allow keeps a locked file; a card that asks for it does not.
        var held = LockedFiles.Parse(List).Held(["CLAUDE.md"], "Add a rule to CLAUDE.md.");

        Assert.Equal(["CLAUDE.md"], held);
    }

    [Fact]
    public void Held_NamedByCardFileTheCardNames_KeepsIt()
    {
        var held = LockedFiles.Parse(List).Held(["src/backend/Runs/LoopRules.cs"], "Change LoopRules.cs so the bound counts from the decision.");

        Assert.Empty(held);
    }

    [Fact]
    public void Held_NamedByCardFileTheCardDoesNotName_HoldsIt()
    {
        var held = LockedFiles.Parse(List).Held(["start.cmd"], "Make the board faster.");

        Assert.Equal(["start.cmd"], held);
    }

    [Theory]
    [InlineData("Edit start.cmd", true)]
    [InlineData("Edit `start.cmd`.", true)]
    [InlineData("See src/backend/Runs/LoopRules.cs", true)]
    [InlineData("See BigLoopRules.cs", false)]
    [InlineData("Edit start.cmd.bak", false)]
    [InlineData("Edit restart.cmd", false)]
    [InlineData("Nothing named here", false)]
    public void Names_CardText_FindsTheFileOnlyAsAWordOfItsOwn(string card, bool named)
    {
        var path = card.Contains("cmd", StringComparison.Ordinal) ? "start.cmd" : "src/backend/Runs/LoopRules.cs";

        Assert.Equal(named, LockedFiles.Names(card, path));
    }
}
