using KnowledgeNetworkCode.Orchestration.Agents;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Agents;

/// <summary>
/// A brief's version is the hash of exactly the text an agent is handed: its title and body, never
/// its comments.
/// </summary>
public sealed class TaskBriefTests
{
    private static TaskBrief Brief(string title, string body, params IssueComment[] comments) => new()
    {
        Repository = "someone/some-repo",
        Title = title,
        Body = body,
        Comments = comments,
    };

    [Fact]
    public void CardVersion_TitleChanged_Differs()
    {
        Brief("The title", "The body.").CardVersion.ShouldNotBe(
            Brief("Another title", "The body.").CardVersion);
    }

    [Fact]
    public void CardVersion_BodyChanged_Differs()
    {
        Brief("The title", "The body.").CardVersion.ShouldNotBe(
            Brief("The title", "Another body.").CardVersion);
    }

    [Fact]
    public void CardVersion_SameTitleAndBody_IsEqual()
    {
        Brief("The title", "The body.").CardVersion.ShouldBe(
            Brief("The title", "The body.").CardVersion);
    }

    [Fact]
    public void CardVersion_OnlyCommentsDiffer_IsEqual()
    {
        var written = DateTimeOffset.Parse("2026-10-24T10:00:00Z");

        Brief("The title", "The body.").CardVersion.ShouldBe(
            Brief("The title", "The body.", new IssueComment("someone", written, "A comment.", false))
                .CardVersion);
    }
}
