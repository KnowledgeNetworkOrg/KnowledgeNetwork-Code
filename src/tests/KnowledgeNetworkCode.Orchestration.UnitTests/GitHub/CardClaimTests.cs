using KnowledgeNetworkCode.Orchestration.GitHub;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.GitHub;

/// <summary>Adding the person starting a run to the assignees of its card.</summary>
public sealed class CardClaimTests
{
    [Fact]
    public async Task ClaimAsync_Always_AddsTheLoginThroughTheIssuesAssigneesCall()
    {
        var (claim, gh, _) = Ready();

        await claim.ClaimAsync("acme/widgets", 12);

        await gh.Received(1).RunAsync(
            Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[]
            {
                "api", "--method", "POST",
                "repos/acme/widgets/issues/12/assignees",
                "-f", "assignees[]=alice",
            })),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("alice")]
    [InlineData("Alice")]
    public async Task ClaimAsync_AnswerListsTheLogin_ReturnsNull(string held)
    {
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns($$"""{"assignees":[{"login":"{{held}}"}]}""");

        var sentence = await new CardClaim(SignedInAs("alice"), gh).ClaimAsync("acme/widgets", 12);

        sentence.ShouldBeNull();
    }

    [Fact]
    public async Task ClaimAsync_AnotherRepositoryAndNumber_UsesThemInThePath()
    {
        var (claim, gh, _) = Ready();

        await claim.ClaimAsync("other-org/lib", 7);

        await gh.Received(1).RunAsync(
            Arg.Is<IReadOnlyList<string>>(args => args.Contains("repos/other-org/lib/issues/7/assignees")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ClaimAsync_AnswerDoesNotListTheLogin_ReturnsTheDroppedSentence()
    {
        var (claim, _, _) = Ready(answer: """{"assignees":[{"login":"bob"}]}""");

        var sentence = await claim.ClaimAsync("acme/widgets", 12);

        sentence.ShouldBe(
            "GitHub did not add alice as an assignee of acme/widgets #12; "
            + "you may not be allowed to be assigned in that repository. The run goes on.");
    }

    [Fact]
    public async Task ClaimAsync_GhThrows_ReturnsTheRefusedSentence()
    {
        var (claim, gh, _) = Ready();
        gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new GitHubCliException("no")));

        var sentence = await claim.ClaimAsync("acme/widgets", 12);

        sentence.ShouldBe("GitHub did not assign acme/widgets #12 to alice. The run goes on.");
    }

    [Fact]
    public async Task ClaimAsync_AnswerIsNotJson_ReturnsTheRefusedSentence()
    {
        var (claim, _, _) = Ready(answer: "not json");

        var sentence = await claim.ClaimAsync("acme/widgets", 12);

        sentence.ShouldBe("GitHub did not assign acme/widgets #12 to alice. The run goes on.");
    }

    [Fact]
    public async Task ClaimAsync_SignInThrows_ReturnsTheUnreadableSentenceAndAssignsNothing()
    {
        var signIn = Substitute.For<IForgeSignIn>();
        signIn.LoginAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new GitHubCliException("no")));
        var gh = Substitute.For<IGhCliRunner>();

        var sentence = await new CardClaim(signIn, gh).ClaimAsync("acme/widgets", 12);

        sentence.ShouldBe(
            "The card was not assigned to you, because the tool could not read your GitHub login. "
            + "The run goes on.");
        await gh.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ClaimAsync_Cancelled_PassesItThrough()
    {
        var signIn = Substitute.For<IForgeSignIn>();
        signIn.LoginAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new OperationCanceledException()));
        var gh = Substitute.For<IGhCliRunner>();

        await Should.ThrowAsync<OperationCanceledException>(
            () => new CardClaim(signIn, gh).ClaimAsync("acme/widgets", 12));
    }

    private static IForgeSignIn SignedInAs(string login)
    {
        var signIn = Substitute.For<IForgeSignIn>();
        signIn.LoginAsync(Arg.Any<CancellationToken>()).Returns(login);

        return signIn;
    }

    private static (CardClaim Claim, IGhCliRunner Gh, IForgeSignIn SignIn) Ready(
        string login = "alice",
        string answer = """{"assignees":[{"login":"alice"}]}""")
    {
        var signIn = SignedInAs(login);
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(answer);

        return (new CardClaim(signIn, gh), gh, signIn);
    }
}
