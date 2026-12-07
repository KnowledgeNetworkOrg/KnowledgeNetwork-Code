using KnowledgeNetworkCode.Orchestration.GitHub;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.GitHub;

/// <summary>Reading the GitHub login this computer is signed in as.</summary>
public sealed class ForgeSignInTests
{
    [Fact]
    public async Task LoginAsync_Always_AsksGhForTheUser()
    {
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns("""{"login":"alice"}""");

        await new ForgeSignIn(gh).LoginAsync();

        await gh.Received(1).RunAsync(
            Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[] { "api", "user" })),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("""{"login":"alice"}""")]
    [InlineData("""{"login":" alice \n"}""")]
    public async Task LoginAsync_AnswerHasALogin_ReturnsItTrimmed(string answer)
    {
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(answer);

        var login = await new ForgeSignIn(gh).LoginAsync();

        login.ShouldBe("alice");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("")]
    public async Task LoginAsync_AnswerHasNoLogin_Throws(string answer)
    {
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(answer);

        var caught = await Should.ThrowAsync<GitHubCliException>(() => new ForgeSignIn(gh).LoginAsync());

        caught.Message.ShouldBe("GitHub did not give a login.");
    }

    [Fact]
    public async Task LoginAsync_GhFails_ThrowsTheSameException()
    {
        var failure = new GitHubCliException("gh is not signed in");
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(failure));

        var caught = await Should.ThrowAsync<GitHubCliException>(() => new ForgeSignIn(gh).LoginAsync());

        caught.ShouldBeSameAs(failure);
    }
}
