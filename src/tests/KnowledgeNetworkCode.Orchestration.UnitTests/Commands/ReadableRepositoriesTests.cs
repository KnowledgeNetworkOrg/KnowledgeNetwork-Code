using KnowledgeNetworkCode.Orchestration.Board;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Commands;

public sealed class ReadableRepositoriesTests
{
    [Theory]
    [InlineData("acme/one")]
    [InlineData("acme/two")]
    [InlineData("ACME/one")]
    public void Includes_OwnerOfAListedBoard_ReadsItInAnyCase(string repository)
    {
        var rule = Rule(ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 1)));

        rule.Includes(repository).ShouldBeTrue();
    }

    [Theory]
    [InlineData("other/one")]
    [InlineData("acmeextra/one")]
    [InlineData("acm/one")]
    [InlineData("acme")]
    [InlineData("")]
    public void Includes_OwnerOfNoListedBoard_RefusesIt(string repository)
    {
        var rule = Rule(ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 1)));

        rule.Includes(repository).ShouldBeFalse();
    }

    [Theory]
    [InlineData("other/one")]
    [InlineData("OTHER/One")]
    public void Includes_RepositoryOfAHeldRun_ReadsItInAnyCase(string repository)
    {
        var held = RunBuilder.Usual().InRepository("other/one").Build();
        var rule = Rule(ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 1)), held);

        rule.Includes(repository).ShouldBeTrue();
    }

    [Fact]
    public void Includes_OtherRepositoryOfAHeldRunsOwner_RefusesIt()
    {
        var held = RunBuilder.Usual().InRepository("other/one").Build();
        var rule = Rule(ListedBoardsBuilder.Listing(ListedBoardsBuilder.Entry("acme", 1)), held);

        rule.Includes("other/two").ShouldBeFalse();
    }

    [Fact]
    public void Includes_RefusingProjectsEarlierBoard_ReadsItsOwner()
    {
        var boards = new ListedBoards(
            new FixedListedProjects(ListedBoardsBuilder.Refusing("beta", 7)),
            new BoardOptions());

        Rule(boards).Includes("beta/anything").ShouldBeTrue();
    }

    [Fact]
    public void Includes_NoProjectListed_ReadsTheShippedBoardsOwner()
    {
        var boards = new ListedBoards(
            new FixedListedProjects(),
            new BoardOptions { Owner = "shipped", ProjectNumber = 1 });
        var rule = Rule(boards);

        rule.Includes("shipped/one").ShouldBeTrue();
        rule.Includes("acme/one").ShouldBeFalse();
    }

    private static ReadableRepositories Rule(ListedBoards boards, params Run[] runs)
    {
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.All().Returns(runs);

        return new ReadableRepositories(boards, coordinator);
    }
}
