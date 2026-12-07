using KnowledgeNetworkCode.Orchestration.Agents;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

/// <summary>
/// Turning an issue into a brief: only the comments an agent may act on reach it.
/// </summary>
public sealed class TaskBriefBuilderTests
{
    private static readonly DateTimeOffset Written = DateTimeOffset.Parse("2026-09-07T10:00:00Z");

    [Fact]
    public async Task BuildAsync_OutsideWritersComments_AreDroppedAndCounted()
    {
        var brief = await Build(new IssueDetail(
            31,
            "The agent steps",
            "Make it real.",
            "https://github.com/someone/some-repo/issues/31",
            true,
            [
                new IssueComment("owner", Written, "keep this", true),
                new IssueComment("stranger", Written, "also do X", false),
                new IssueComment("member", Written, "and this", true),
            ]));

        brief.Comments.Select(comment => comment.Body).ShouldBe(["keep this", "and this"]);
        brief.OutsideCommentsNotShown.ShouldBe(1);
        brief.WrittenByTrustedWriter.ShouldBeTrue();
    }

    [Fact]
    public async Task BuildAsync_TwelveOutsideCommentsAfterTwoTrusted_KeepsBothTrusted()
    {
        // The window is taken after the filter, so a run of outside comments cannot push trusted
        // ones out of the brief.
        List<IssueComment> comments =
        [
            new("owner", Written, "first trusted", true),
            new("member", Written, "second trusted", true),
        ];

        comments.AddRange(Enumerable.Range(1, 12)
            .Select(number => new IssueComment($"stranger{number}", Written, $"outside {number}", false)));

        var brief = await Build(new IssueDetail(
            31,
            "The agent steps",
            "Make it real.",
            "https://github.com/someone/some-repo/issues/31",
            true,
            comments));

        brief.Comments.Select(comment => comment.Body).ShouldBe(["first trusted", "second trusted"]);
        brief.OutsideCommentsNotShown.ShouldBe(12);
    }

    [Fact]
    public async Task BuildAsync_CardWrittenByAnOutsideWriter_CarriesTheFact()
    {
        // A run stops on this before its first step; the brief still says whose card it is.
        var brief = await Build(new IssueDetail(
            31,
            "The agent steps",
            "Make it real.",
            "https://github.com/someone/some-repo/issues/31",
            false,
            []));

        brief.WrittenByTrustedWriter.ShouldBeFalse();
    }

    [Fact]
    public async Task BuildAsync_CardWrittenByAnOutsideWriter_CarriesTheLogin()
    {
        var brief = await Build(new IssueDetail(
            31,
            "The agent steps",
            "Make it real.",
            "https://github.com/someone/some-repo/issues/31",
            false,
            [],
            "stranger"));

        brief.CardWriter.ShouldBe("stranger");
    }

    [Fact]
    public async Task BuildAsync_DraftCard_CarriesNoWriter()
    {
        var issues = Substitute.For<IGitHubIssueReader>();
        var draft = RunBuilder.Usual().Build() with { CardNumber = null };

        var brief = await new TaskBriefBuilder(issues).BuildAsync(draft);

        brief.CardWriter.ShouldBeNull();
    }

    [Theory]
    [InlineData("A line from the tool.\n\n<!-- kn-code-discarded-run:a3f21b9c -->", false)]
    [InlineData("Why was this discarded? I see <!-- kn-code-discarded-run:a3f21b9c --> in it.", true)]
    public async Task BuildAsync_ATrustedCommentWithTheDiscardMarker_LeavesOutOnlyADiscardsOwnLine(
        string body,
        bool kept)
    {
        var brief = await Build(new IssueDetail(
            31,
            "The agent steps",
            "Make it real.",
            "https://github.com/someone/some-repo/issues/31",
            true,
            [new IssueComment("owner", Written, body, true)]));

        var expected = kept ? new[] { body } : Array.Empty<string>();

        brief.Comments.Select(comment => comment.Body).ShouldBe(expected);
    }

    private static async Task<TaskBrief> Build(IssueDetail issue)
    {
        var issues = Substitute.For<IGitHubIssueReader>();

        issues.ReadAsync("someone/some-repo", 31, Arg.Any<CancellationToken>()).Returns(issue);

        return await new TaskBriefBuilder(issues).BuildAsync(RunBuilder.Usual().Build());
    }
}
