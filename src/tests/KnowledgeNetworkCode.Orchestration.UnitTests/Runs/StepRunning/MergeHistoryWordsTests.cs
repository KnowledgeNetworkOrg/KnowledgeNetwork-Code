using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>The account of a merge's two sides, as both the Resolve prompt and the reviewers read it.</summary>
public sealed class MergeHistoryWordsTests
{
    [Fact]
    public void Account_BothSidesWithCommits_MatchesApprovedText()
    {
        var history = new MergeHistory(
            new MergeSideHistory(
                9,
                2,
                [
                    new HistoryCommit("e41b0aa", "Edit #755", ["src/Reader.cs"]),
                    new HistoryCommit("a1b2c3d", "Second run commit", []),
                ]),
            new MergeSideHistory(
                14,
                3,
                [new HistoryCommit("3f2a1c9", "Under Exhaustive, ... (#753)", ["src/Reader.cs", "src/Writer.cs"])]));

        MergeHistoryWords.Account(history, 2)
            .ShouldMatchApproved(b => b.NoDiff());
    }

    [Theory]
    [InlineData("one-file")]
    [InlineData("none-touching")]
    [InlineData("more-commits")]
    [InlineData("more-files")]
    [InlineData("long-subject")]
    [InlineData("angle-brackets")]
    [InlineData("no-files")]
    public void Account_EachCase_SaysWhatWasLeftOut(string testCase)
    {
        var (history, files, expected) = testCase switch
        {
            "one-file" => (
                Side(1, 1, new HistoryCommit("e41b0aa", "Edit #755", ["src/Reader.cs"])),
                1,
                "e41b0aa Edit #755"),
            "none-touching" => (
                new MergeHistory(
                    new MergeSideHistory(4, 0, []),
                    new MergeSideHistory(0, 0, [])),
                2,
                "(No commit on this side touched these files.)"),
            "more-commits" => (
                new MergeHistory(
                    new MergeSideHistory(
                        20,
                        8,
                        [
                            new HistoryCommit("a1", "One", ["src/Reader.cs"]),
                            new HistoryCommit("a2", "Two", ["src/Reader.cs"]),
                        ]),
                    new MergeSideHistory(0, 0, [])),
                2,
                "and 6 more touched these files"),
            "more-files" => (
                Side(
                    1,
                    1,
                    new HistoryCommit(
                        "e41b0aa",
                        "Edit #755",
                        ["a.md", "b.md", "c.md", "d.md", "e.md", "f.md"])),
                2,
                "a.md, b.md, c.md, d.md and 2 more"),
            "long-subject" => (
                Side(1, 1, new HistoryCommit("e41b0aa", new string('a', 200), [])),
                2,
                "e41b0aa " + new string('a', 159) + "…"),
            "angle-brackets" => (
                Side(1, 1, new HistoryCommit("e41b0aa", "Read <the card> first", [])),
                2,
                "Read &lt;the card&gt; first"),
            "no-files" => (
                Side(1, 1, new HistoryCommit("e41b0aa", "A merge", [])),
                2,
                "e41b0aa A merge"),
            _ => throw new ArgumentOutOfRangeException(nameof(testCase), testCase, "Not a case."),
        };

        var account = MergeHistoryWords.Account(history, files);

        account.ShouldContain(expected, Case.Sensitive);

        if (testCase is "one-file" or "no-files")
        {
            account.ShouldNotContain("[", Case.Sensitive);
        }
    }

    private static MergeHistory Side(int commits, int touching, HistoryCommit commit) =>
        new(
            new MergeSideHistory(commits, touching, [commit]),
            new MergeSideHistory(0, 0, []));
}
