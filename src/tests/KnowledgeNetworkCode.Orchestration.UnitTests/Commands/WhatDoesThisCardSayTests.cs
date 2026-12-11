using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Commands;

public sealed class WhatDoesThisCardSayTests
{
    private static readonly Caller Caller = new("caller-1", "The caller");

    private static readonly ListedBoards Boards =
        ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 1));

    [Theory]
    [InlineData("acme")]
    [InlineData("acme/")]
    [InlineData("/one")]
    [InlineData("acme/one/two")]
    [InlineData("acme/ one")]
    public async Task RunAsync_RepositoryNotOwnerSlashName_RefusesAsWrongInput(string repository)
    {
        var cards = Substitute.For<IGitHubIssueReader>();

        var answer = await Ask(cards, repository: repository);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.WrongInput);
        answer.Refusal.Sentence.ShouldContain(repository);
        answer.Refusal.Sentence.ShouldNotContain("GitHub", Case.Insensitive);
        await NoCardAsked(cards);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("1.5")]
    [InlineData("abc")]
    [InlineData("#12")]
    [InlineData("99999999999")]
    public async Task RunAsync_NumberNotAPositiveWholeNumber_RefusesAsWrongInput(string number)
    {
        var cards = Substitute.For<IGitHubIssueReader>();

        var answer = await Ask(cards, number: number);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.WrongInput);
        answer.Refusal.Sentence.ShouldNotContain("GitHub", Case.Insensitive);
        await NoCardAsked(cards);
    }

    [Fact]
    public async Task RunAsync_RepositoryNotRead_RefusesAsNoSuchThingWithoutAsking()
    {
        var cards = Substitute.For<IGitHubIssueReader>();

        var answer = await Ask(cards, repository: "other/one", number: "5");

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("other/one");
        answer.Refusal.Sentence.ShouldContain("#5");
        answer.Refusal.Sentence.ShouldNotContain("GitHub", Case.Insensitive);
        await NoCardAsked(cards);
    }

    [Fact]
    public async Task RunAsync_CardNotFound_RefusesInTheSameWordsAsARepositoryNotRead()
    {
        var unread = await Ask(
            Substitute.For<IGitHubIssueReader>(), repository: "other/one", number: "5");
        var cards = Substitute.For<IGitHubIssueReader>();
        cards.ReadCardAsync("acme/one", 5, Arg.Any<CancellationToken>())
            .Returns<Task<IssueCardDetail>>(_ => throw new GitHubCliException(
                "The GitHub CLI exited with code 1: gone", notFound: true));

        var answer = await Ask(cards, repository: "acme/one", number: "5");

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.Replace("acme/one", "{repository}")
            .ShouldBe(unread.Refusal!.Sentence.Replace("other/one", "{repository}"));
    }

    [Fact]
    public async Task RunAsync_ReaderFailsForAnotherReason_RefusesAsFailedAndKeepsTheProvidersWordsOut()
    {
        var cards = Substitute.For<IGitHubIssueReader>();
        cards.ReadCardAsync("acme/one", 5, Arg.Any<CancellationToken>())
            .Returns<Task<IssueCardDetail>>(_ => throw new GitHubCliException(
                @"The GitHub CLI exited with code 4: could not read C:\marker\hosts.yml"));

        var answer = await Ask(cards, repository: "acme/one", number: "5");

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.Failed);
        answer.Refusal.Sentence.ShouldStartWith("The card #5 in 'acme/one' could not be read.");
        answer.Refusal.Sentence.ShouldNotContain("marker", Case.Insensitive);
        answer.Refusal.Sentence.ShouldNotContain("GitHub", Case.Insensitive);
    }

    [Fact]
    public async Task RunAsync_CardInARepositoryRead_GivesItsTextAndNewestComments()
    {
        var written = DateTimeOffset.Parse("2026-12-01T09:00:00Z");
        var first = DateTimeOffset.Parse("2026-12-02T10:00:00Z");
        var second = DateTimeOffset.Parse("2026-12-02T11:00:00Z");
        var cards = Substitute.For<IGitHubIssueReader>();
        cards.ReadCardAsync("acme/one", 12, Arg.Any<CancellationToken>())
            .Returns(new IssueCardDetail(
                "The body.",
                "writer",
                written,
                150,
                [
                    new IssueCardComment("c1", "first", first, "older"),
                    new IssueCardComment("c2", null, second, "newer"),
                ])
            {
                Title = "The card",
                State = "OPEN",
                Url = "https://example.test/acme/one/12",
                Labels = ["bug", "help wanted"],
            });

        var answer = await Ask(cards);

        var facts = answer.Facts.ShouldBeOfType<CardText>();

        facts.Repository.ShouldBe("acme/one");
        facts.Number.ShouldBe(12);
        facts.Title.ShouldBe("The card");
        facts.State.ShouldBe("OPEN");
        facts.Url.ShouldBe("https://example.test/acme/one/12");
        facts.Labels.ShouldBe(["bug", "help wanted"]);
        facts.Author.ShouldBe("writer");
        facts.CreatedAt.ShouldBe(written);
        facts.Body.ShouldBe("The body.");
        facts.CommentCount.ShouldBe(150);
        facts.Comments.Select(comment => (comment.By, comment.At, comment.Body))
            .ShouldBe([("first", first, "older"), (null, second, "newer")]);
        answer.Json().ShouldNotContain("c1");
    }

    [Fact]
    public async Task RunAsync_CardWithNoWriterAndADeletedCommenter_GivesNullsNotNames()
    {
        var written = DateTimeOffset.Parse("2026-12-01T09:00:00Z");
        var at = DateTimeOffset.Parse("2026-12-02T10:00:00Z");
        var cards = Substitute.For<IGitHubIssueReader>();
        cards.ReadCardAsync("acme/one", 12, Arg.Any<CancellationToken>())
            .Returns(new IssueCardDetail(
                "x", "", written, 1, [new IssueCardComment("c1", null, at, "gone")]));

        var answer = await Ask(cards);

        var facts = answer.Facts.ShouldBeOfType<CardText>();

        facts.Author.ShouldBeNull();
        facts.Comments.ShouldHaveSingleItem().By.ShouldBeNull();
        facts.Labels.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_InputsWithSpaces_AsksForTheTrimmedCard()
    {
        var cards = Substitute.For<IGitHubIssueReader>();
        cards.ReadCardAsync("acme/one", 12, Arg.Any<CancellationToken>())
            .Returns(new IssueCardDetail(
                "x", "writer", DateTimeOffset.Parse("2026-12-01T09:00:00Z"), 0, []));

        var answer = await Ask(cards, repository: " acme/one ", number: " 12 ");

        var facts = answer.Facts.ShouldBeOfType<CardText>();

        facts.Repository.ShouldBe("acme/one");
        facts.Number.ShouldBe(12);
    }

    [Fact]
    public void Description_Always_NamesNoProvider()
    {
        var command = new WhatDoesThisCardSay(
            Substitute.For<IGitHubIssueReader>(),
            new ReadableRepositories(Boards, Substitute.For<IRunCoordinator>()));

        command.Description.Name.ShouldBe("what_does_this_card_say");
        command.Description.Group.ShouldBe(CommandGroup.Read);
        command.Description.Description.ShouldNotContain("GitHub", Case.Insensitive);

        foreach (var input in command.Description.Inputs)
        {
            input.Description.ShouldNotContain("GitHub", Case.Insensitive);
        }
    }

    private static Task<CommandAnswer> Ask(
        IGitHubIssueReader cards,
        string repository = "acme/one",
        string number = "12")
    {
        var held = Substitute.For<IRunCoordinator>();
        held.All().Returns(Array.Empty<Run>());

        return new CommandCatalogue(
                [new WhatDoesThisCardSay(cards, new ReadableRepositories(Boards, held))],
                NullLogger<CommandCatalogue>.Instance,
                new HeldResults())
            .RunAsync(
                "what_does_this_card_say",
                new Dictionary<string, string>
                {
                    ["repository"] = repository,
                    ["number"] = number,
                },
                Caller,
                CancellationToken.None);
    }

    private static Task NoCardAsked(IGitHubIssueReader cards) =>
        cards.DidNotReceive().ReadCardAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
}
